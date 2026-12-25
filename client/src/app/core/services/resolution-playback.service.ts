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
import { Announcement } from './announcement';
import {
  AuraKind, FloatCue, FogView, MoveEasing, PLAYBACK_TIMING, PlaybackBeat, PlaybackPhase, PlaybackTiming, Spotlight, StatusView,
  buildTimeline, offBoard, positionsAfterResolution, positionsBeforeResolution,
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

/** `localStorage` key for the playback speed a player picked (1, 1.5 or 2). */
export const SPEED_STORAGE_KEY = 'rpg.playback.speed';
/**
 * `localStorage` key for a playback speed set by automated tests (E2E sets it to match the API's `Playback:Speed`, so
 * they don't sit through every animation). Any number from 1 to 20; it wins over the player's pick on each load.
 */
export const SPEED_OVERRIDE_KEY = 'rpg.playback.speedOverride';
/** The speeds offered to players during live playback. */
export const PLAYER_SPEEDS = [1, 1.5, 2] as const;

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
  /** How each token eases into the cell it's gliding to (by combatant; linear when not listed). */
  readonly easing = signal<Record<string, MoveEasing>>({});
  /**
   * Cells the camera should fit, set by the beat before a tick's movement (every walk the viewer will see) and cleared by
   * the next beat. The camera zooms out if it has to, then holds still while everyone moves.
   */
  readonly frameCells = signal<Position[]>([]);
  /** The paths being walked this tick (drawn as arrows), by combatant; empty outside a tick's movement. */
  readonly paths = signal<Record<string, Position[]>>({});
  /** Who the exchange being played involves (lit; everyone else dimmed), or null between exchanges. */
  readonly spotlight = signal<Spotlight | null>(null);
  /** The card in the middle of the map (an exchange's roll and outcome, who fell), or null. */
  readonly announcement = signal<Announcement | null>(null);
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
  readonly speed = signal(loadSpeed());
  readonly paused = signal(false);
  /** The beats of the round being played, or of the last one played; empty before the first and after `reset()`. */
  readonly beats = signal<PlaybackBeat[]>([]);
  /** Index in `beats` of the last beat applied; -1 before the first. */
  readonly beatIndex = signal(-1);
  private stepRequests = 0;
  private wake: (() => void) | null = null;
  /** Ends the wait of the beat on screen early (Skip). */
  private wakeSleep: (() => void) | null = null;
  /** Skip was pressed: the rest of the round is applied at once. */
  private skipping = false;
  /** The framing of the tick's movement being played (from its camera beat until the movement is over), or null. */
  private tickFrame: Position[] | null = null;

  private readonly hp = signal<Record<string, number>>({});
  /** Stamina so far (stamina rules only). */
  private readonly stamina = signal<Record<string, number>>({});
  private readonly statuses = signal<Record<string, StatusView>>({});
  private readonly conditions = signal<Record<string, ActiveConditionDto[]>>({});
  /** Prepared reactions watching as far as playback has shown (3B.6): combatant → ability name. */
  private readonly watching = signal<Record<string, string>>({});
  /** Who is Hidden as far as playback has shown (3C PR 4). */
  private readonly hidden = signal<Record<string, boolean>>({});
  /** At 0 HP mid-tick but still acting until the tick's exchanges are over. */
  private readonly staggered = signal<Record<string, boolean>>({});
  /** Whose action in the tick playing has played out (an exchange of theirs reached its log beat). */
  private readonly acted = signal<Record<string, boolean>>({});

  /** The pauses and animation lengths playback uses (the Scene Lab can try others with `setTiming`). */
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

  /**
   * Playback speed multiplier: 0.5 = half speed. Applies from the next beat. A player's choice (`remember`) is kept in
   * `localStorage` for the next round and visit; the Scene Lab's isn't.
   */
  setSpeed(speed: number, remember = false): void {
    const value = speed > 0 ? speed : 1;
    this.speed.set(value);
    if (remember) {
      try { localStorage.setItem(SPEED_STORAGE_KEY, String(value)); } catch { /* storage unavailable: this visit only */ }
    }
  }

  /** Back to the player's own speed (what the Scene Lab does on leaving). */
  restoreSpeed(): void {
    this.speed.set(loadSpeed());
  }

  /** Tries other pause and animation lengths (Scene Lab `?timing=`); `{}` puts the defaults back. From the next round. */
  setTiming(overrides: Partial<PlaybackTiming>): void {
    this.timing = { ...PLAYBACK_TIMING, ...overrides };
  }

  /** Jumps to the end of the round being played: the rest is applied at once (the feed still gets every line). */
  skipToEnd(): void {
    if (!this.playing()) return;
    this.skipping = true;
    const wake = this.wakeSleep;
    this.wakeSleep = null;
    wake?.();
    this.wakeUp();
  }

  /** HP to show for a combatant: what playback has revealed so far, else the store's (never below 0). */
  hpOf(c: Combatant): number {
    const hp = this.playing() ? this.hp()[c.id] ?? c.currentHp : c.currentHp;
    return Math.max(0, hp);
  }

  /** Stamina to show: what playback has revealed so far, else the store's; null without the stamina rules. 0 or less is Winded. */
  staminaOf(c: Combatant): number | null {
    if (!c.stamina) return null;
    return this.playing() ? this.stamina()[c.id] ?? c.stamina.current : c.stamina.current;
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
    const chip = channelingChip(leyAt(field, at), c.leyAffinities, c.channelingPowerBonus);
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

  /** At 0 HP but still up until the tick's exchanges are over (they fall with the others after the last one). */
  isStaggered(c: Combatant): boolean {
    return this.playing() && !!this.staggered()[c.id];
  }

  /** Whether this combatant's action in the tick playing has played out (so its outcome can be shown). */
  hasActed(combatantId: string): boolean {
    return !!this.acted()[combatantId];
  }

  /** Dimmed because the exchange being played doesn't involve them. */
  isDimmed(combatantId: string): boolean {
    const spot = this.spotlight();
    return spot !== null && !spot.lit.includes(combatantId);
  }

  /** Out of the fight as far as the screen has shown: downed, stable, dead or escaped. */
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
    this.easing.set({});
    this.frameCells.set([]);
    this.paths.set({});
    this.skipping = false;
    this.tickFrame = null;
    this.spotlight.set(null);
    this.announcement.set(null);
    this.staggered.set({});
    this.acted.set({});
    this.auras.set([]);
    this.floats.set([]);
    this.focusCells.set([]);
    this.hp.set({});
    this.stamina.set({});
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
    this.stamina.set(Object.fromEntries(combatantsBefore.flatMap(c => c.stamina ? [[c.id, c.stamina.current]] : [])));
    this.statuses.set(Object.fromEntries(combatantsBefore.map(c =>
      [c.id, { status: c.status as CombatantStatus, bleedoutRoundsLeft: c.bleedoutRoundsLeft }])));
    const conditionsBefore = Object.fromEntries(combatantsBefore.map(c => [c.id, c.conditions ?? []]));
    this.conditions.set(conditionsBefore);
    this.watching.set({});
    this.staggered.set({});
    this.acted.set({});
    this.spotlight.set(null);
    this.announcement.set(null);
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

    const hpBefore = Object.fromEntries(combatantsBefore.map(c => [c.id, c.currentHp]));
    const beats = buildTimeline(payload, this.timing, conditionsBefore, fog ?? undefined, hpBefore);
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
      const quiet = i < fastForwardTo || this.skipping;
      this.apply(beat, quiet, i > 0 && i === fastForwardTo);
      this.beatIndex.set(i);
      if (quiet) continue;
      await this.sleep(beat.durationMs / this.speed());
      await this.hold(generation);
    }
    if (generation !== this.generation) return;
    this.finish();
  }

  /** @param landing the first beat shown after a fast-forward: it frames the tick's movement if that was skipped past. */
  private apply(beat: PlaybackBeat, quiet = false, landing = false): void {
    if (beat.tick + 1 !== this.tick()) this.acted.set({});
    this.tick.set(beat.tick + 1);
    this.phase.set(beat.phase);
    if (beat.positions) {
      this.moveMs.set(quiet ? 0 : (beat.moveMs ?? 0) / this.speed());
      this.easing.set(beat.easing ?? {});
      this.positions.update(p => ({ ...p, ...beat.positions }));
    }
    if (beat.exits) { // SPRINT_H2_2 E8
      const gridWidth = this.store.selectSnapshot(MapState.gridWidth);
      const gridHeight = this.store.selectSnapshot(MapState.gridHeight);
      this.moveMs.set(quiet ? 0 : (beat.moveMs ?? 0) / this.speed());
      this.easing.set({});
      this.positions.update(p => ({
        ...p, ...Object.fromEntries(beat.exits!.filter(id => p[id]).map(id => [id, offBoard(p[id], gridWidth, gridHeight)])),
      }));
    }
    // Paths stay drawn from the preview until the tick's movement is over (reactions mid-walk included).
    const walking = beat.phase === 'paths' || beat.phase === 'movement' || beat.phase === 'reaction';
    if (beat.paths) this.paths.set(beat.paths);
    else if (!walking && Object.keys(this.paths()).length > 0) this.paths.set({});
    const shown = this.positions();
    if (beat.frame) this.tickFrame = beat.frame;
    else if (!walking) this.tickFrame = null;
    // Whose action in the tick has played out (the round timeline shows its outcome from then on).
    if (beat.acted) this.acted.update(a => ({ ...a, ...Object.fromEntries(beat.acted!.map(id => [id, true])) }));
    // Fast-forwarded beats don't move the camera: only the beat playback lands on does.
    // The spotlight and the card belong to the beat on screen: a beat without them lets go.
    if (!quiet) {
      this.spotlight.set(beat.spotlight ?? null);
      this.announcement.set(beat.announce ?? null);
      this.frameCells.set(beat.frame ?? (landing ? this.tickFrame ?? [] : []));
      this.focusCells.set((beat.focus ?? []).map(id => shown[id]).filter((p): p is Position => !!p));
    }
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
    if (beat.stamina) this.stamina.update(s => ({ ...s, ...beat.stamina }));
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
    if (beat.staggered) this.staggered.update(st => ({ ...st, ...beat.staggered }));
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
    this.easing.set({});
    this.focusCells.set([]);
    this.frameCells.set([]);
    this.paths.set({});
    this.spotlight.set(null);
    this.announcement.set(null);
    this.staggered.set({});
    this.acted.set({});
    this.skipping = false;
    // Replay what waited, in order; stop if one of them starts another playback.
    while (this.deferred.length > 0 && !this.playing())
      this.deferred.shift()!();
  }

  /** While paused, waits for `resume()` or a `step()` (each step lets one beat through). */
  private async hold(generation: number): Promise<void> {
    while (this.paused() && generation === this.generation && !this.skipping) {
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

  /** Waits `ms`, or less if Skip is pressed meanwhile. */
  private sleep(ms: number): Promise<void> {
    if (this.skipping) return Promise.resolve();
    return new Promise(resolve => {
      const timer = setTimeout(done, ms);
      const self = this;
      function done(): void {
        clearTimeout(timer);
        if (self.wakeSleep === done) self.wakeSleep = null;
        resolve();
      }
      this.wakeSleep = done;
    });
  }
}

/**
 * The speed the player picked last time (1 when they never did, or it isn't one of `PLAYER_SPEEDS`), unless a test
 * set `SPEED_OVERRIDE_KEY`.
 */
function loadSpeed(): number {
  try {
    const override = Number(localStorage.getItem(SPEED_OVERRIDE_KEY));
    if (override >= 1 && override <= 20) return override;
    const saved = Number(localStorage.getItem(SPEED_STORAGE_KEY));
    return (PLAYER_SPEEDS as readonly number[]).includes(saved) ? saved : 1;
  } catch {
    return 1;
  }
}

/** An enemy seen only mid-round in a fogged copy (3C PR 2): enough to draw its token while it's in view. */
function standIn(id: string, name: string): Combatant {
  return fromPlanningRow({
    id, userId: '', characterName: name, currentHp: 0, maxHp: 0, isDefeated: false, combatantType: 'monster',
    isAiControlled: true, status: 'standing', bleedoutRoundsLeft: 0,
  } as PlanningCombatantDto);
}
