import { Injectable, signal } from '@angular/core';
import { Actions, ofActionDispatched, Store } from '@ngxs/store';
import { ActiveConditionDto, PlanningCombatantDto, ResolutionPayload } from '../../contracts/hub-contracts.generated';
import { ClearEncounter, EncounterStarted, ResolutionCompleted } from '../../state/encounter/encounter.actions';
import { Combatant, CombatantStatus } from '../../state/encounter/encounter.model';
import { EncounterState, fromPlanningRow } from '../../state/encounter/encounter.state';
import { ApplyResolutionPositions } from '../../state/map/map.actions';
import { MapState } from '../../state/map/map.state';
import { Position } from '../../state/map/map.state.model';
import { AddFeedBatch } from '../../state/feed/feed.actions';
import { leyAt } from '../../rules/ley-field';
import { channelingChip } from '../../rules/channeling-preview';
import { hiddenChip } from '../../rules/hiding';
import {
  AuraKind, FloatCue, FogView, PLAYBACK_TIMING, PlaybackBeat, PlaybackPhase, PlaybackTiming, StatusView,
  buildTimeline, positionsAfterResolution, positionsBeforeResolution,
} from './playback-timeline';

export interface ActiveAura {
  key: number;
  combatantId: string;
  kind: AuraKind;
}

export interface ActiveFloat extends FloatCue {
  key: number;
}

/**
 * How a combatant shows in a fogged round's playback (3C PR 2): on screen, a faded "last seen" ghost where it was when it
 * went out of sight, or not at all (not seen yet this round).
 */
export type Sighting = 'shown' | 'ghost' | 'hidden';

/** Options for reviewing a round in the Scene Lab (`/lab`); live play never passes any. */
export interface PlaybackOptions {
  /**
   * Apply the first `fastForwardTo` beats at once (no waits, no auras or floating text, tokens jump), then play on from
   * that beat. Feed lines of the skipped beats are still added.
   */
  fastForwardTo?: number;
}

/**
 * Plays back a round's resolution on every screen that shows it (grid, tracker, feed).
 *
 * The store gets the round's final state the moment `ResolutionCompleted` arrives (it stays the
 * source of truth). While playback runs, this service holds what the screen should show *so far*:
 * positions, revealed HP, defeats, auras and floating text. Read them through `positions`,
 * `hpOf()` and `isDefeated()`.
 *
 * Encounter events that arrive mid-playback (the next planning phase, lock-ins, the encounter's
 * end) wait in a queue until playback finishes. See `afterPlayback`.
 */
@Injectable({ providedIn: 'root' })
export class ResolutionPlaybackService {
  readonly playing = signal(false);
  /** 1-based tick being played, and how many ticks the round has. */
  readonly tick = signal(0);
  readonly tickCount = signal(0);
  /** The part of the tick being played (movement → attacks → defeats), or null when not playing. */
  readonly phase = signal<PlaybackPhase | null>(null);
  /**
   * The round being played, or the last one played (kept for review until the encounter is left).
   * Null before the first resolution.
   */
  readonly resolution = signal<ResolutionPayload | null>(null);
  /** Token positions so far. Only meaningful while `playing`. */
  readonly positions = signal<Record<string, Position>>({});
  /** How long tokens take to glide to a new position (0 = jump). */
  readonly moveMs = signal(0);
  readonly auras = signal<ActiveAura[]>([]);
  readonly floats = signal<ActiveFloat[]>([]);
  /**
   * The cells of the combatants the current beat involves (SPRINT_3M M4), where they stand as of that beat: the map
   * camera brings them into view. Empty when the beat involves no one, and outside playback.
   */
  readonly focusCells = signal<Position[]>([]);
  /**
   * Fogged playback (3C PR 2): everyone who may appear this round (the board before it, enemies that came into view,
   * and stand-ins for enemies only seen mid-round), or null when the round isn't fogged (the store's combatants are).
   */
  readonly roster = signal<Combatant[] | null>(null);
  private readonly sightings = signal<Record<string, Sighting>>({});

  /**
   * Review controls (Scene Lab, docs/design/SCENE_LAB.md). Live play leaves them alone: speed 1, never paused. They
   * survive `reset()` (they're the viewer's choice, not the round's), so whoever sets them puts them back.
   */
  readonly speed = signal(1);
  readonly paused = signal(false);
  /** The beats of the round being played, or of the last one played; empty before the first and after `reset()`. */
  readonly beats = signal<PlaybackBeat[]>([]);
  /** Index in `beats` of the last beat applied; -1 before the first. */
  readonly beatIndex = signal(-1);
  private stepRequests = 0;
  private wake: (() => void) | null = null;

  private readonly hp = signal<Record<string, number>>({});
  private readonly statuses = signal<Record<string, StatusView>>({});
  private readonly conditions = signal<Record<string, ActiveConditionDto[]>>({});
  /** Prepared reactions watching as far as playback has shown (3B.6): combatant → ability name. */
  private readonly watching = signal<Record<string, string>>({});
  /** Who is Hidden as far as playback has shown (3C PR 4). */
  private readonly hidden = signal<Record<string, boolean>>({});

  timing: PlaybackTiming = PLAYBACK_TIMING;

  private readonly leyField;
  private readonly storePositions;

  private deferred: Array<() => void> = [];
  /** Bumped by every start and reset; a running playback stops when it no longer matches. */
  private generation = 0;
  private nextKey = 0;

  constructor(private store: Store, actions$: Actions) {
    this.leyField = this.store.selectSignal(MapState.leyField);
    this.storePositions = this.store.selectSignal(MapState.positions);
    // Leaving or restarting an encounter abandons its playback and anything waiting on it.
    actions$.pipe(ofActionDispatched(ClearEncounter, EncounterStarted)).subscribe(() => this.reset());
  }

  /** Runs `fn` now, or once the current playback (and anything queued before it) has finished. */
  afterPlayback(fn: () => void): void {
    if (this.playing()) this.deferred.push(fn);
    else fn();
  }

  /** Handles a `ResolutionCompleted` from the server: updates the store and plays the round. */
  receiveResolution(payload: ResolutionPayload, options: PlaybackOptions = {}): void {
    this.afterPlayback(() => this.start(payload, options));
  }

  /** Holds playback after the current beat (Scene Lab). */
  pause(): void {
    this.paused.set(true);
  }

  /** Lets a paused playback go on. */
  resume(): void {
    this.paused.set(false);
    this.wakeUp();
  }

  /** Pauses (if playing freely) and lets exactly one more beat play. */
  step(): void {
    this.paused.set(true);
    this.stepRequests++;
    this.wakeUp();
  }

  /** Playback speed multiplier (Scene Lab): 0.5 = half speed. Applies from the next beat. */
  setSpeed(speed: number): void {
    this.speed.set(speed > 0 ? speed : 1);
  }

  /** HP to show for a combatant: what playback has revealed so far, else the store's (never below 0). */
  hpOf(c: Combatant): number {
    const hp = this.playing() ? this.hp()[c.id] ?? c.currentHp : c.currentHp;
    return Math.max(0, hp);
  }

  /** Status to show (3B.5): what playback has revealed so far, else the store's. */
  statusOf(c: Combatant): StatusView {
    const shown = this.playing() ? this.statuses()[c.id] : undefined;
    return shown ?? { status: c.status, bleedoutRoundsLeft: c.bleedoutRoundsLeft };
  }

  /**
   * Conditions to show (3B.4): what playback has revealed so far, else the store's. Ends with the derived Channeling chip
   * (3M.5) when the combatant stands on a ley cell (where playback shows it, so it comes and goes as tokens step on and
   * off) with ley affinities, worked out from the map as the server does.
   */
  conditionsOf(c: Combatant): ActiveConditionDto[] {
    const conditions = (this.playing() ? this.conditions()[c.id] : undefined) ?? c.conditions ?? [];
    // Hidden (3C PR 4) shows as a derived chip too.
    const shown = this.hiddenOf(c) ? [...conditions, hiddenChip()] : conditions;
    const field = this.leyField();
    if (field.size === 0 || c.leyAffinities.length === 0 || this.isDefeated(c)) return shown;
    const at = this.playing() ? this.positions()[c.id] ?? this.storePositions()[c.id] : this.storePositions()[c.id];
    const chip = channelingChip(leyAt(field, at), c.leyAffinities);
    return chip ? [...shown, chip] : shown;
  }

  /**
   * The prepared reaction the combatant is watching with, as far as playback has shown (3B.6), or null: from the start
   * of its tick until it fires, the combatant falls or the round ends. Only during playback.
   */
  watchingOf(c: Combatant): string | null {
    if (!this.playing() || this.isDefeated(c)) return null;
    return this.watching()[c.id] ?? null;
  }

  /**
   * Hidden from its enemies (3C PR 4) as far as playback has shown, else the store's. The server only ever sends a Hidden
   * combatant to its own side and the GM.
   */
  hiddenOf(c: Combatant): boolean {
    if (this.isDefeated(c)) return false;
    return this.playing() ? this.hidden()[c.id] ?? c.isHidden : c.isHidden;
  }

  /** How a combatant shows during a fogged round's playback (3C PR 2); always 'shown' otherwise. */
  sightingOf(id: string): Sighting {
    if (!this.playing() || this.roster() === null) return 'shown';
    return this.sightings()[id] ?? 'shown';
  }

  /** Out of the fight as far as the screen has shown: downed, stable or dead. */
  isDefeated(c: Combatant): boolean {
    return this.statusOf(c).status !== 'standing';
  }

  /** Stops any playback and drops everything waiting on it. */
  reset(): void {
    this.generation++;
    this.deferred = [];
    this.stepRequests = 0;
    this.wakeUp();
    this.beats.set([]);
    this.beatIndex.set(-1);
    this.playing.set(false);
    this.tick.set(0);
    this.tickCount.set(0);
    this.phase.set(null);
    this.resolution.set(null);
    this.positions.set({});
    this.moveMs.set(0);
    this.auras.set([]);
    this.floats.set([]);
    this.focusCells.set([]);
    this.hp.set({});
    this.statuses.set({});
    this.conditions.set({});
    this.watching.set({});
    this.hidden.set({});
    this.roster.set(null);
    this.sightings.set({});
  }

  private start(payload: ResolutionPayload, options: PlaybackOptions): void {
    const combatantsBefore = this.store.selectSnapshot(EncounterState.combatants);
    const positionsBefore = this.store.selectSnapshot(MapState.positions);

    // Playback state first, so nothing renders the final state before playback takes over.
    const generation = ++this.generation;
    this.positions.set(positionsBeforeResolution(positionsBefore, payload.ticks));
    this.hp.set(Object.fromEntries(combatantsBefore.map(c => [c.id, c.currentHp])));
    this.statuses.set(Object.fromEntries(combatantsBefore.map(c =>
      [c.id, { status: c.status as CombatantStatus, bleedoutRoundsLeft: c.bleedoutRoundsLeft }])));
    const conditionsBefore = Object.fromEntries(combatantsBefore.map(c => [c.id, c.conditions ?? []]));
    this.conditions.set(conditionsBefore);
    this.watching.set({});
    this.hidden.set(Object.fromEntries(combatantsBefore.map(c => [c.id, c.isHidden])));
    const fog = this.fogFor(payload, combatantsBefore, positionsBefore);
    this.moveMs.set(0);
    this.tick.set(0);
    this.tickCount.set(payload.ticks.length);
    this.phase.set(null);
    this.resolution.set(payload);
    this.playing.set(true);

    this.store.dispatch(new ResolutionCompleted(payload));
    this.store.dispatch(new ApplyResolutionPositions(
      positionsAfterResolution(positionsBefore, payload.ticks, payload.fogged ? payload.updatedCombatants : [])));

    const beats = buildTimeline(payload, this.timing, conditionsBefore, fog ?? undefined);
    this.beats.set(beats);
    this.beatIndex.set(-1);
    this.stepRequests = 0;
    void this.play(beats, generation, options.fastForwardTo ?? 0);
  }

  /**
   * Sets up a player's fogged round (3C PR 2): the roster and who is on screen as it starts. Enemies that come into view
   * later start hidden; ones only seen mid-round get a stand-in combatant (their row isn't sent).
   */
  private fogFor(payload: ResolutionPayload, before: Combatant[], positions: Record<string, Position>): FogView | null {
    if (!payload.fogged) {
      this.roster.set(null);
      this.sightings.set({});
      return null;
    }
    const roster = [...before];
    const known = new Set(roster.map(c => c.id));
    const add = (c: Combatant) => { if (!known.has(c.id)) { known.add(c.id); roster.push(c); } };
    for (const u of payload.updatedCombatants ?? []) add(fromPlanningRow(u));
    for (const tick of payload.ticks) {
      for (const m of tick.movements) add(standIn(m.combatantId, m.combatantName));
      for (const x of tick.sightings ?? []) add(standIn(x.combatantId, x.combatantName));
    }
    const allies = new Set(roster.filter(c => c.combatantType === 'player').map(c => c.id));
    const shownAtStart = new Set(before.filter(c => positions[c.id]).map(c => c.id));
    this.roster.set(roster);
    this.sightings.set(Object.fromEntries(roster.map(c => [c.id, shownAtStart.has(c.id) || allies.has(c.id) ? 'shown' : 'hidden'])));
    return { allies, shownAtStart };
  }

  private async play(beats: PlaybackBeat[], generation: number, fastForwardTo: number): Promise<void> {
    for (const [i, beat] of beats.entries()) {
      if (generation !== this.generation) return;
      const quiet = i < fastForwardTo;
      this.apply(beat, quiet);
      this.beatIndex.set(i);
      if (quiet) continue;
      await this.sleep(beat.durationMs / this.speed());
      await this.hold(generation);
    }
    if (generation !== this.generation) return;
    this.finish();
  }

  private apply(beat: PlaybackBeat, quiet = false): void {
    this.tick.set(beat.tick + 1);
    this.phase.set(beat.phase);
    if (beat.positions) {
      this.moveMs.set(quiet ? 0 : (beat.moveMs ?? 0) / this.speed());
      this.positions.update(p => ({ ...p, ...beat.positions }));
    }
    const shown = this.positions();
    // Fast-forwarded beats don't move the camera: only the beat playback lands on does.
    if (!quiet) this.focusCells.set((beat.focus ?? []).map(id => shown[id]).filter((p): p is Position => !!p));
    for (const cue of quiet ? [] : beat.auras ?? []) {
      const key = this.nextKey++;
      this.auras.update(list => [...list, { ...cue, key }]);
      setTimeout(() => this.auras.update(list => list.filter(a => a.key !== key)), this.timing.auraMs / this.speed());
    }
    for (const cue of quiet ? [] : beat.floats ?? []) {
      const key = this.nextKey++;
      this.floats.update(list => [...list, { ...cue, key }]);
      setTimeout(() => this.floats.update(list => list.filter(f => f.key !== key)), this.timing.floatMs / this.speed());
    }
    if (beat.hp) this.hp.update(hp => ({ ...hp, ...beat.hp }));
    if (beat.statuses) this.statuses.update(st => ({ ...st, ...beat.statuses }));
    if (beat.conditions) this.conditions.update(c => ({ ...c, ...beat.conditions }));
    if (beat.feed?.length) this.store.dispatch(new AddFeedBatch(beat.feed));
    if (beat.visible) {
      const changes = beat.visible;
      this.sightings.update(v => {
        const next = { ...v };
        for (const [id, seen] of Object.entries(changes)) next[id] = seen ? 'shown' : 'ghost';
        return next;
      });
    }
    if (beat.hidden) this.hidden.update(h => ({ ...h, ...beat.hidden }));
    if (beat.watching) {
      const changes = beat.watching;
      this.watching.update(w => {
        const next = { ...w };
        for (const [id, name] of Object.entries(changes)) {
          if (name === null) delete next[id]; else next[id] = name;
        }
        return next;
      });
    }
  }

  private finish(): void {
    // Auras and floating text left over expire on their own timers.
    this.playing.set(false);
    this.tick.set(0);
    this.tickCount.set(0);
    this.phase.set(null);
    this.moveMs.set(0);
    this.focusCells.set([]);
    // Replay what waited, in order; stop if one of them starts another playback.
    while (this.deferred.length > 0 && !this.playing())
      this.deferred.shift()!();
  }

  /** While paused, waits for `resume()` or a `step()` (each step lets one beat through). */
  private async hold(generation: number): Promise<void> {
    while (this.paused() && generation === this.generation) {
      if (this.stepRequests > 0) {
        this.stepRequests--;
        return;
      }
      await new Promise<void>(resolve => (this.wake = resolve));
    }
  }

  private wakeUp(): void {
    const wake = this.wake;
    this.wake = null;
    wake?.();
  }

  private sleep(ms: number): Promise<void> {
    return new Promise(resolve => setTimeout(resolve, ms));
  }
}

/** An enemy seen only mid-round in a fogged copy (3C PR 2): enough to draw its token while it's in view. */
function standIn(id: string, name: string): Combatant {
  return fromPlanningRow({
    id, userId: '', characterName: name, currentHp: 0, maxHp: 0, isDefeated: false, combatantType: 'monster',
    isAiControlled: true, status: 'standing', bleedoutRoundsLeft: 0,
  } as PlanningCombatantDto);
}
