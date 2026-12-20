import {
  AbilityUseResult, ActiveConditionDto, ConditionDto, ConditionResult, MovementResult, PositionDto, ReactionResult,
  ResolutionPayload, RevealedResult, SightingDto, TickResult,
} from '../../contracts/hub-contracts.generated';
import { CombatantStatus, toStatus } from '../../state/encounter/encounter.model';
import {
  Announcement, announceAttack, announceFalls, announceHeal, announceTrigger, announceWastedAbility,
} from './announcement';

/**
 * Turns a round's resolution (ticks from the server) into a timeline of beats for the client to
 * play back. Pure: no Angular, no timers. ResolutionPlaybackService plays the beats in order,
 * applying each one and then waiting its durationMs.
 *
 * To add a new kind of animation, give PlaybackBeat a new cue field, fill it here, and render it
 * from the service's state.
 */

/**
 * Grey: the attacker missed. Green: the attacker hit. Red: the combatant was hit. Teal: stabilized
 * (3B.5). Soft green: healed or back on their feet (3B.3). Blue / purple: got a beneficial / harmful
 * condition (3B.4). Orange lunge: struck out at a mover in a reaction (3B.6). A parry shows as a blue (buff) shield (3B.6 PR 3).
 * Fog: a red edge flash on someone hit by an enemy the viewer can't see (3C PR 2).
 */
export type AuraKind = 'miss' | 'hit' | 'hurt' | 'stabilize' | 'heal' | 'buff' | 'debuff' | 'lunge' | 'fog';

/** A combatant's status as shown (3B.5). */
export interface StatusView {
  status: CombatantStatus;
  bleedoutRoundsLeft: number;
}

export interface AuraCue {
  combatantId: string;
  kind: AuraKind;
}

export interface FloatCue {
  /** The combatant the text floats above. */
  combatantId: string;
  text: string;
  /**
   * damage: red; miss: grey; wasted: grey italic, above the attacker; status: down / stabilized /
   * bleeding (3B.5); ability: the ability's name above its user (3B.3); heal: green +n, and UP for
   * someone back on their feet (3B.3); buff / debuff: a condition's name as it lands (3B.4);
   * periodic: orange end-of-round damage from a condition, with an icon for its tag (3B.4 PR 2);
   * reaction: the reaction's label (OPPORTUNITY, ⚡ BRACE, ⚡ PARRY, ⚡ INTERCEPT) above the reactor (3B.6), and
   * AMBUSH! / ❗ SPOTTED over someone leaving hiding (3C PR 4).
   */
  kind: 'damage' | 'miss' | 'wasted' | 'status' | 'ability' | 'heal' | 'buff' | 'debuff' | 'periodic' | 'reaction';
}

/** A small icon for a periodic effect's tags (3B.4 PR 2): flame, poison, or none. */
export function periodicIcon(tags: readonly string[]): string {
  if (tags.includes('flame')) return '🔥';
  if (tags.includes('poison')) return '☠';
  return '';
}

/** Short words for why an attack was wasted (the server's wastedReason). */
export function wastedLabel(reason: string | null): string {
  switch (reason) {
    case 'target_defeated': return 'target down';
    case 'out_of_melee_reach': return 'out of reach';
    case 'invalid_target': return 'no target';
    case 'target_not_downed': return 'not bleeding out';
    case 'out_of_range': return 'out of range';
    case 'on_cooldown': return 'on cooldown';
    case 'not_in_loadout': return 'no such ability';
    case 'invalid_target_type': return 'wrong target';
    case 'no_targets': return 'no targets';
    case 'missed': return 'missed';
    case 'no_line_of_sight': return 'no line of sight';
    case 'target_hidden': return 'vanished';
    case 'seen': return 'seen';
    default: return 'wasted';
  }
}

export type PlaybackPhase =
  'frame' | 'paths' | 'movement' | 'attacks' | 'defeats' | 'revives' | 'effects' | 'spotted' | 'periodic' | 'bleedout' | 'expiries' | 'unused' | 'idle';

/**
 * One exchange (an attack, a heal, an attack trigger) plays as four beats: `lead` lights who's involved and dims the
 * rest, `announce` shows its card, `impact` lands it (auras, numbers, HP), `log` puts its line in the feed and lets go.
 */
export type ExchangeStep = 'lead' | 'announce' | 'impact' | 'log';

/** Who an exchange involves: lit, with everyone else dimmed. The actor gets a gold ring, the target a red one. */
export interface Spotlight {
  lit: string[];
  actor?: string;
  target?: string;
}

export interface PlaybackBeat {
  /** 0-based tick this beat belongs to. */
  tick: number;
  phase: PlaybackPhase;
  /** Which part of an exchange this beat is (attacks phase only). */
  step?: ExchangeStep;
  /** Who the exchange being played involves; everyone else is dimmed. None: nobody dimmed. */
  spotlight?: Spotlight;
  /** The card in the middle of the map for this beat. None: no card (it fades). */
  announce?: Announcement;
  /**
   * Combatants who reach 0 HP mid-tick and stay up until the tick's exchanges are over (true), or who stop being so
   * (false: healed, or they fell). The rules resolve a tick's attacks together, so someone dropped by the first one still
   * makes their own.
   */
  staggered?: Record<string, boolean>;
  /** How long to hold this beat before the next one starts. */
  durationMs: number;
  /** Positions that change at the start of this beat (movement steps). */
  positions?: Record<string, PositionDto>;
  /** How long tokens take to glide to their new positions. */
  moveMs?: number;
  /**
   * How each token moving at this beat eases into its new cell: a mover speeds up on its first step, slows down on its
   * last (or where a reaction stops it), and glides at an even speed in between, so a walk reads as one movement.
   */
  easing?: Record<string, MoveEasing>;
  /**
   * Cells the camera should fit before the tick's movement (where every mover starts, walks and ends): it pans, and
   * zooms out if it has to, so the whole movement can be watched without the camera moving during it.
   */
  frame?: PositionDto[];
  /**
   * The paths the tick's movers are about to walk, drawn as arrows from this beat until the movement is over. Only
   * movers the viewer sees for their whole walk (a fogged round doesn't draw an enemy's path out of sight).
   */
  paths?: Record<string, PositionDto[]>;
  auras?: AuraCue[];
  floats?: FloatCue[];
  /** HP revealed at this beat. */
  hp?: Record<string, number>;
  /** Statuses that change at this beat (going down, dying, stabilized, bleeding out) (3B.5). */
  statuses?: Record<string, StatusView>;
  /** Combatants whose conditions change at this beat, with their whole list as shown from now on (3B.4). */
  conditions?: Record<string, ActiveConditionDto[]>;
  /** Feed lines added at this beat. */
  feed?: string[];
  /**
   * Prepared reactions that start or stop watching at this beat (3B.6): combatant → the ability's name (shown as a 👁
   * badge on the token from now on), or null to take the badge off (it fired, or the round ended).
   */
  watching?: Record<string, string | null>;
  /**
   * Fog of war (3C PR 2): enemies that come into sight (true) or go out of it (false) at this beat. Out of sight, a
   * token stays where it was last seen as a faded "last seen" ghost. Only in a player's fogged copy of a round.
   */
  visible?: Record<string, boolean>;
  /**
   * Hiding (3C PR 4): combatants that become Hidden (true: a Hide worked) or leave hiding (false: they gave themselves
   * away, or were spotted) at this beat. A Hidden token is drawn translucent with a 🫥 chip.
   */
  hidden?: Record<string, boolean>;
  /**
   * The combatants this beat involves (movers, attackers and targets, reactors, anyone whose HP, status, conditions or
   * watching changes), in a stable order: the camera brings their cells into view during playback (SPRINT_3M M4).
   */
  focus?: string[];
}

/**
 * A player's view of a fogged round (3C PR 2, SPRINT_3C V14): who is on their side (always visible) and which enemies
 * were on screen as the round started. The timeline then shows an enemy only at the steps the server says it was seen.
 */
export interface FogView {
  allies: ReadonlySet<string>;
  shownAtStart: ReadonlySet<string>;
}

/** The step of a movement's `index`-th path cell (3C PR 2: a fogged move's `pathSteps`; else one cell per step). */
export function stepOf(m: MovementResult, index: number): number {
  return m.pathSteps ? m.pathSteps[index] : index;
}

/** The last step a movement shows a cell for (0 for an empty or one-cell path). */
export function lastStep(m: MovementResult): number {
  return m.path.length === 0 ? 0 : stepOf(m, m.path.length - 1);
}

/**
 * Where a mover stands at `step` as far as this payload says: its path cell for that step, or undefined (it has stopped,
 * or in a fogged round the viewer didn't see it then).
 */
export function cellAtStep(m: MovementResult, step: number): PositionDto | undefined {
  if (!m.pathSteps) return step < m.path.length ? m.path[step] : undefined;
  const i = m.pathSteps.indexOf(step);
  return i >= 0 ? m.path[i] : undefined;
}

/** Everyone a beat involves, from the cues it already carries (SPRINT_3M M4): its `focus`. */
export function beatFocus(beat: PlaybackBeat): string[] {
  const ids = new Set<string>();
  const add = (keys: Iterable<string>) => { for (const id of keys) ids.add(id); };
  add(Object.keys(beat.positions ?? {}));
  add((beat.auras ?? []).map(a => a.combatantId));
  add((beat.floats ?? []).map(f => f.combatantId));
  add(Object.keys(beat.hp ?? {}));
  add(Object.keys(beat.statuses ?? {}));
  add(Object.keys(beat.conditions ?? {}));
  add(Object.keys(beat.watching ?? {}));
  add(Object.entries(beat.visible ?? {}).filter(([, v]) => v).map(([id]) => id));
  add(Object.keys(beat.hidden ?? {}));
  add(beat.spotlight?.lit ?? []);
  return [...ids];
}

/** How a token eases into the cell it moves to at a beat (see `MOVE_EASING_CSS`). */
export type MoveEasing = 'in' | 'linear' | 'out' | 'in-out';

/**
 * CSS timing functions for `MoveEasing`. 'in' ends, and 'out' starts, at the same speed as 'linear' (their curves' slope
 * there is 1), so a walk of several cells speeds up, glides and slows down without a jolt between cells.
 */
export const MOVE_EASING_CSS: Record<MoveEasing, string> = {
  'in': 'cubic-bezier(0.33, 0, 0.67, 0.67)',
  'linear': 'linear',
  'out': 'cubic-bezier(0.33, 0.33, 0.67, 1)',
  'in-out': 'ease-in-out',
};

export interface PlaybackTiming {
  /** Before a tick's movement: a pause with the board still (so the last thing that happened can sink in)... */
  framePauseMs: number;
  /** ...then the camera eases to fit every mover's walk... */
  cameraMs: number;
  /** ...then the paths about to be walked are drawn, and held this long before anyone moves. */
  pathPreviewMs: number;
  /** A tick's movement takes about this long, whatever the path length... */
  moveTotalMs: number;
  /** ...but each cell takes at least minStepMs and at most maxStepMs. */
  minStepMs: number;
  maxStepMs: number;
  /** An exchange: the spotlight comes up (who's involved lit, the rest dimmed, the camera brings them into view)... */
  spotlightLeadMs: number;
  /** ...its card is read (the roll, every modifier, the outcome)... */
  announceMs: number;
  /** ...it lands (auras, numbers, HP)... */
  impactMs: number;
  /** ...and its line goes in the log as the spotlight lets go, before the next one. */
  betweenMs: number;
  /** Hold on a movement step where a reaction fired (3B.6), so the strike can be read before the mover walks on. */
  reactionMs: number;
  /** How long the card of a wasted action (out of reach, on cooldown…) is read; it has no impact beat. */
  wastedMs: number;
  /** Hold for a tick with nothing to show (defend, idle, only wasted attacks). */
  idleMs: number;
  /** Hold while defeated tokens fade (and a tick's fallen are named on a card). */
  defeatMs: number;
  /** Hold while revived tokens get back up (3B.3). */
  reviveMs: number;
  /** Hold after a tick's stabilizes (3B.5). */
  effectMs: number;
  /** Hold after a tick's spots (3C PR 4), so the newly seen enemy can be found. */
  spottedMs: number;
  /** Hold for the end-of-round periodic damage and healing (3B.4 PR 2). */
  periodicMs: number;
  /** Hold for the end-of-round bleedout step (3B.5). */
  bleedoutMs: number;
  /** Hold for the end-of-round step where conditions run out (3B.4). */
  expiryMs: number;
  /** Hold for the end-of-round note on prepared reactions that never fired (3B.6). */
  unusedMs: number;
  /** How long an aura glows. */
  auraMs: number;
  /** How long floating damage / MISS text lingers (it may outlast its beat). */
  floatMs: number;
}

export const PLAYBACK_TIMING: PlaybackTiming = {
  framePauseMs: 500,
  cameraMs: 600,
  pathPreviewMs: 700,
  moveTotalMs: 1200,
  minStepMs: 150,
  maxStepMs: 300,
  spotlightLeadMs: 450,
  announceMs: 1400,
  impactMs: 650,
  betweenMs: 500,
  reactionMs: 1100,
  wastedMs: 900,
  idleMs: 400,
  defeatMs: 1000,
  reviveMs: 900,
  effectMs: 1200,
  spottedMs: 1200,
  periodicMs: 1500,
  bleedoutMs: 1500,
  expiryMs: 900,
  unusedMs: 700,
  auraMs: 1000,
  floatMs: 2500,
};

/**
 * Feed line for one movement result. A one-cell path that wasn't blocked means the combatant chose
 * to stay put. A move made by an ability (Dash, Charge) names it: "Scout moves to (9, 5) with Dash".
 * A Disengage says so ("Mira disengages to (5, 6)"), and a mover a reaction dropped "falls at (5, 7)" (3B.6).
 */
export function movementFeedText(movement: MovementResult, abilityName?: string): string {
  // A fogged round (3C PR 2): seen walking out of sight (no final cell), or coming into it mid-move.
  if (!movement.finalPosition) return `${movement.combatantName} moves out of sight`;
  const { x, y } = movement.finalPosition;
  if (movement.pathSteps && movement.pathSteps[0] > 0) return `${movement.combatantName} comes into sight at (${x}, ${y})`;
  if (movement.stopReason === 'fell') return `${movement.combatantName} falls at (${x}, ${y})`;
  if (movement.disengaging && !abilityName && movement.path.length > 1)
    return `${movement.combatantName} disengages to (${x}, ${y})${movement.wasBlocked ? ' (blocked)' : ''}`;
  if (abilityName) {
    if (movement.path.length <= 1 && !movement.wasBlocked) return `${movement.combatantName} stays at (${x}, ${y}) (${abilityName})`;
    return `${movement.combatantName} moves to (${x}, ${y}) with ${abilityName}${movement.wasBlocked ? ' (blocked)' : ''}`;
  }
  if (movement.path.length <= 1 && !movement.wasBlocked) {
    return `${movement.combatantName} stays put at (${x}, ${y})`;
  }
  return `${movement.combatantName} moves to (${x}, ${y})${movement.wasBlocked ? ' (blocked)' : ''}`;
}

/**
 * Where everyone stood when the round started. A mover's first path cell is its starting cell
 * (paths include the origin), so this holds whatever `positions` currently says about movers.
 * Everyone else keeps their position from `positions`.
 */
export function positionsBeforeResolution(
  positions: Record<string, PositionDto>, ticks: TickResult[]): Record<string, PositionDto> {
  const start = { ...positions };
  const seen = new Set<string>();
  for (const tick of ticks) {
    for (const m of tick.movements) {
      if (seen.has(m.combatantId)) continue;
      seen.add(m.combatantId);
      // A fogged move first seen mid-way (3C PR 2) doesn't say where it started.
      const first = m.path.length > 0 && stepOf(m, 0) === 0 ? m.path[0] : null;
      if (first) start[m.combatantId] = first;
    }
  }
  return start;
}

/**
 * Where everyone stands after the round: each mover's last final position, then where the end-of-round rows say (3C PR 2:
 * an enemy that came into view without moving).
 */
export function positionsAfterResolution(
  positions: Record<string, PositionDto>, ticks: TickResult[], updated: ResolutionPayload['updatedCombatants'] = []): Record<string, PositionDto> {
  const end = { ...positions };
  for (const tick of ticks)
    for (const m of tick.movements)
      if (m.finalPosition) end[m.combatantId] = m.finalPosition;
  for (const u of updated ?? [])
    if (u.position) end[u.id] = u.position;
  return end;
}

/**
 * Follows which enemies a player sees through a fogged round (3C PR 2, SPRINT_3C V6): an enemy is in sight at a movement
 * step when its fogged move or its sighting lists that step, and after the movement when its move kept a final cell or
 * its sighting says `seenAfterMovement`. An enemy the tick says nothing about is out of sight. Allies are always seen.
 * Only changes are written to the beats (`visible`).
 */
class SightTracker {
  private readonly shown = new Map<string, boolean>();
  private moves = new Map<string, MovementResult>();
  private sightings = new Map<string, SightingDto>();
  /** Spotted at the end of the current tick (3C PR 4): seen from then on, whatever the tick's movement said. */
  private spotted = new Set<string>();

  constructor(private readonly fog: FogView) {
    for (const id of fog.shownAtStart) if (!fog.allies.has(id)) this.shown.set(id, true);
  }

  startTick(tick: TickResult): void {
    this.spotted = new Set();
    this.moves = new Map();
    this.sightings = new Map();
    for (const m of tick.movements) {
      if (this.fog.allies.has(m.combatantId)) continue;
      this.moves.set(m.combatantId, m); // an ability's move comes after a plain one in the same tick: keep the last
      if (!this.shown.has(m.combatantId)) this.shown.set(m.combatantId, false);
    }
    for (const x of tick.sightings ?? []) {
      if (this.fog.allies.has(x.combatantId)) continue;
      this.sightings.set(x.combatantId, x);
      if (!this.shown.has(x.combatantId)) this.shown.set(x.combatantId, false);
    }
  }

  /**
   * The viewer sees this walk from its first cell to its last (allies always; an enemy on screen as the tick starts that
   * stays in sight all the way): its path may be drawn and framed before it's walked, without giving anything away.
   */
  seesWholeWalk(m: MovementResult): boolean {
    if (this.fog.allies.has(m.combatantId)) return true;
    return this.shown.get(m.combatantId) === true && m.finalPosition !== null
      && (!m.pathSteps || m.pathSteps.every((s, i) => s === i));
  }

  applyStep(beat: PlaybackBeat, step: number): void {
    this.apply(beat, id => {
      const m = this.moves.get(id);
      if (m) return m.pathSteps ? m.pathSteps.includes(step) : true;
      return this.sightings.get(id)?.steps.includes(step) ?? false;
    });
  }

  applyAfterMovement(beat: PlaybackBeat): void {
    this.apply(beat, id => {
      const m = this.moves.get(id);
      if (m) return m.finalPosition !== null;
      return this.sightings.get(id)?.seenAfterMovement ?? false;
    });
  }

  /** A Hidden enemy the viewer's side just spotted (3C PR 4): in sight from now on, until the next tick says otherwise. */
  show(beat: PlaybackBeat, id: string): void {
    if (this.fog.allies.has(id)) return;
    this.spotted.add(id);
    if (this.shown.get(id) === true) return;
    this.shown.set(id, true);
    beat.visible = { ...beat.visible, [id]: true };
  }

  private apply(beat: PlaybackBeat, seen: (id: string) => boolean): void {
    for (const [id, was] of this.shown) {
      if (this.spotted.has(id)) continue;
      const now = seen(id);
      if (now === was) continue;
      this.shown.set(id, now);
      beat.visible = { ...beat.visible, [id]: now };
    }
  }
}

/**
 * Follows everyone's conditions through a round (3B.4), so chips can change as playback reaches each
 * event: starts from the conditions before the round, adds or refreshes them as they land, clears
 * them when someone falls, and ends on the server's lists after the round.
 */
class ConditionTracker {
  private readonly lists = new Map<string, ActiveConditionDto[]>();
  private readonly definitions = new Map<string, ConditionDto>();

  constructor(before: Record<string, ActiveConditionDto[]>, payload: ResolutionPayload) {
    for (const [id, list] of Object.entries(before)) this.lists.set(id, list);
    const learn = (c: ConditionDto) => { if (!this.definitions.has(c.id)) this.definitions.set(c.id, c); };
    for (const list of Object.values(before)) list.forEach(a => learn(a.condition));
    for (const u of payload.updatedCombatants ?? []) {
      (u.conditions ?? []).forEach(a => learn(a.condition));
      for (const ability of u.abilities ?? []) (ability.appliesConditions ?? []).forEach(a => learn(a.condition));
    }
  }

  /** Applies a condition result; returns the target's new list, or null if nothing changed. */
  apply(r: ConditionResult): ActiveConditionDto[] | null {
    if (r.result !== 'applied' && r.result !== 'refreshed') return null;
    const condition = this.definitions.get(r.conditionId) ?? {
      id: r.conditionId, name: r.conditionName, description: '', harmful: r.harmful, tags: [],
      modifiers: { accuracy: 0, dodge: 0, attackKind: 'any', damageDealt: 0, damageTaken: null, movement: 0, ap: 0, periodic: null, blocks: [] },
    };
    const entry: ActiveConditionDto = { condition, roundsLeft: r.roundsLeft, sourceId: r.sourceId };
    const list = [...(this.lists.get(r.targetId) ?? [])];
    const i = list.findIndex(a => a.condition.id === r.conditionId);
    if (i >= 0) list[i] = entry; else list.push(entry);
    this.lists.set(r.targetId, list);
    return list;
  }

  /** Someone fell: their conditions are gone (3B.4). Returns true if they had any. */
  clear(combatantId: string): boolean {
    const had = (this.lists.get(combatantId) ?? []).length > 0;
    this.lists.set(combatantId, []);
    return had;
  }
}

/**
 * A reaction cue inside the movement beat of the step it fired on (3B.6): an orange lunge aura and its label
 * (OPPORTUNITY, or the prepared ability's name) over the reactor, `⚔ -4` / MISS over the mover with its HP, and DOWN
 * (with the status) for a mover it dropped, whose token stops there. The beat is held long enough to read it.
 */
function addReactionCues(
  beat: PlaybackBeat, reactions: ReactionResult[], tracker: ConditionTracker, finalBleedout: Map<string, number>,
  timing: PlaybackTiming,
): void {
  const auras: AuraCue[] = [...(beat.auras ?? [])];
  const floats: FloatCue[] = [...(beat.floats ?? [])];
  const hp: Record<string, number> = { ...beat.hp };
  const statuses: Record<string, StatusView> = { ...beat.statuses };
  const conditions: Record<string, ActiveConditionDto[]> = { ...beat.conditions };
  const watching: Record<string, string | null> = { ...beat.watching };
  for (const r of reactions) {
    const label = r.kind === 'opportunity' ? 'OPPORTUNITY' : `⚡ ${(r.abilityName ?? r.abilityId ?? '').toUpperCase()}`;
    // A fogged round (3C PR 2): a reactor the viewer didn't see is null, and so is a trigger it struck in the fog.
    const reactorId = r.reactorId;
    if (reactorId) {
      if (r.kind === 'prepared') watching[reactorId] = null; // it fired: no longer watching (SPRINT_3B6 X9)
      if (!auras.some(a => a.combatantId === reactorId)) auras.push({ combatantId: reactorId, kind: 'lunge' });
      floats.push({ combatantId: reactorId, text: label, kind: 'reaction' });
    }
    const a = r.attack;
    if (!a) continue;
    if (a.wasted) { if (reactorId) floats.push({ combatantId: reactorId, text: wastedLabel(a.wastedReason), kind: 'wasted' }); continue; }
    if (!a.targetId) { if (reactorId) floats.push({ combatantId: reactorId, text: a.hit ? '🌫 hit' : '🌫 miss', kind: 'miss' }); continue; }
    if (!a.hit) { floats.push({ combatantId: a.targetId, text: 'MISS', kind: 'miss' }); continue; }
    if (!auras.some(x => x.combatantId === a.targetId && x.kind === 'hurt')) auras.push({ combatantId: a.targetId, kind: 'hurt' });
    if (!reactorId) auras.push({ combatantId: a.targetId, kind: 'fog' });
    floats.push({ combatantId: a.targetId, text: reactorId ? `⚔ -${a.damage}` : `⚔ -${a.damage} from the fog`, kind: 'damage' });
    hp[a.targetId] = a.targetNewHp;
    if (a.targetDefeated && !statuses[a.targetId]) {
      const status = toStatus(a.targetStatus, true);
      statuses[a.targetId] = { status, bleedoutRoundsLeft: status === 'downed' ? finalBleedout.get(a.targetId) ?? 0 : 0 };
      if (status === 'downed') floats.push({ combatantId: a.targetId, text: 'DOWN', kind: 'damage' });
      if (tracker.clear(a.targetId)) conditions[a.targetId] = [];
    }
  }
  beat.auras = auras;
  beat.floats = floats;
  if (Object.keys(hp).length > 0) beat.hp = hp;
  if (Object.keys(statuses).length > 0) beat.statuses = statuses;
  if (Object.keys(conditions).length > 0) beat.conditions = conditions;
  if (Object.keys(watching).length > 0) beat.watching = watching;
  beat.durationMs = Math.max(beat.durationMs, timing.reactionMs);
}

/** One exchange of a tick, ready to play: who, its card, its line, and what lands. */
interface Exchange {
  actor: string | null;
  target: string | null;
  card: Announcement;
  feed: string[];
  /** Nothing was rolled (out of reach, on cooldown, …): the card says why and nothing lands. */
  wasted: boolean;
  /** The change to the target's HP (damage negative), the server's netted HP, and whether it finished off someone down. */
  hp?: { delta: number; final: number; finishing: boolean };
  auras: AuraCue[];
  floats: FloatCue[];
  /** A prepared reaction that fired: its 👁 badge comes off. */
  watchingOff?: string;
}

/**
 * A tick's exchanges in the order they play (and the log lists them): refused abilities, attack triggers (Parry,
 * Intercept), attacks, heals.
 */
function tickExchanges(
  tick: TickResult, reactions: readonly ReactionResult[], uses: readonly AbilityUseResult[], movedByAbility: ReadonlySet<string>,
): Exchange[] {
  const abilityName = (userId: string | null, abilityId: string | null) => abilityId
    ? uses.find(u => u.combatantId === userId && u.abilityId === abilityId)?.abilityName ?? abilityId
    : undefined;
  // An ability's name floats over its user on its first exchange (unless it already showed as the user moved).
  const named = new Set<string>();
  const nameFloat = (ex: Exchange, userId: string | null, abilityId: string | null) => {
    const key = `${userId}:${abilityId}`;
    if (!userId || !abilityId || movedByAbility.has(userId) || named.has(key)) return;
    named.add(key);
    ex.floats.unshift({ combatantId: userId, text: abilityName(userId, abilityId)!, kind: 'ability' });
  };
  // Nothing was rolled: the reason floats over whoever tried, as well as on the card.
  const wastedFloat = (id: string | null, reason: string | null): FloatCue[] =>
    id ? [{ combatantId: id, text: wastedLabel(reason), kind: 'wasted' }] : [];
  const list: Exchange[] = [];

  // An ability that did nothing (still on cooldown, …), unless it showed as its user moved.
  for (const u of uses.filter(u => u.wastedReason && !movedByAbility.has(u.combatantId)))
    list.push({ actor: u.combatantId, target: null, card: announceWastedAbility(u.combatantName, u.abilityName, u.wastedReason),
      feed: [u.feedText], wasted: true, auras: [], floats: wastedFloat(u.combatantId, u.wastedReason) });

  // Attack triggers (3B.6 PR 3) fire after the movement, before the attacks roll. Parry: a shield (blue) aura. Intercept:
  // the attack lands on the interceptor, so its own exchange shows that.
  for (const r of reactions.filter(r => r.step === 0)) {
    const reactorId = r.reactorId;
    const intercepting = !r.attack && tick.attacks.some(a => a.interceptedFromId && a.targetId === reactorId);
    list.push({
      actor: reactorId, target: r.triggerId, card: announceTrigger(r), feed: [r.feedText], wasted: false,
      auras: reactorId && !intercepting ? [{ combatantId: reactorId, kind: 'buff' }] : [],
      floats: reactorId ? [{ combatantId: reactorId, text: `⚡ ${(r.abilityName ?? r.abilityId ?? '').toUpperCase()}`, kind: 'reaction' }] : [],
      watchingOff: reactorId ?? undefined,
    });
  }

  for (const a of tick.attacks) {
    const ex: Exchange = {
      actor: a.attackerId, target: a.targetId, card: announceAttack(a, abilityName(a.attackerId, a.abilityId)),
      feed: [a.feedText], wasted: a.wasted, auras: [], floats: [],
    };
    list.push(ex);
    if (a.wasted) {
      ex.floats = wastedFloat(a.attackerId, a.wastedReason);
      continue;
    }
    nameFloat(ex, a.attackerId, a.abilityId);
    if (a.attackerId) ex.auras.push({ combatantId: a.attackerId, kind: a.hit ? 'hit' : 'miss' });
    // A shot into the fog (3C PR 2): only hit or miss, said above the attacker.
    if (!a.targetId) {
      if (a.attackerId) ex.floats.push({ combatantId: a.attackerId, text: a.hit ? '🌫 hit' : '🌫 miss', kind: 'miss' });
      continue;
    }
    if (a.hit) ex.auras.push({ combatantId: a.targetId, kind: 'hurt' });
    // From an enemy the viewer can't see (3C PR 2): a red edge flash, and the number says where it came from.
    if (!a.attackerId) ex.auras.push({ combatantId: a.targetId, kind: 'fog' });
    if (!a.hit) ex.floats.push({ combatantId: a.targetId, text: 'MISS', kind: 'miss' });
    else if (a.finishingBlow) ex.floats.push({ combatantId: a.targetId, text: 'finished', kind: 'damage' });
    else ex.floats.push({ combatantId: a.targetId, text: a.attackerId ? `-${a.damage}` : `⚔ -${a.damage} from the fog`, kind: 'damage' });
    ex.hp = { delta: a.hit && !a.finishingBlow ? -a.damage : 0, final: a.targetNewHp, finishing: a.finishingBlow };
  }

  for (const h of tick.heals ?? []) {
    const ex: Exchange = {
      actor: h.healerId, target: h.targetId, card: announceHeal(h, abilityName(h.healerId, h.abilityId)),
      feed: [h.feedText], wasted: !!h.wastedReason, auras: [], floats: [],
    };
    list.push(ex);
    if (h.wastedReason) {
      ex.floats = wastedFloat(h.healerId, h.wastedReason);
      continue;
    }
    nameFloat(ex, h.healerId, h.abilityId);
    if (!h.targetId) continue; // healing someone out of sight (3C PR 2): nothing more to show
    ex.auras.push({ combatantId: h.targetId, kind: 'heal' });
    ex.floats.push({ combatantId: h.targetId, text: `+${h.amount}`, kind: 'heal' });
    ex.hp = { delta: h.amount, final: h.targetNewHp, finishing: false };
  }
  return list;
}

/**
 * The HP to show after each exchange: the target's running HP plus the change (never below 0), and on the last exchange
 * touching a target, the server's netted HP, so the tick always ends where the rules put it.
 */
function exchangeHp(exchanges: readonly Exchange[], hpNow: Map<string, number>): (number | undefined)[] {
  const last = new Map<string, number>();
  exchanges.forEach((ex, i) => { if (ex.hp && ex.target) last.set(ex.target, i); });
  return exchanges.map((ex, i) => {
    if (!ex.hp || !ex.target) return undefined;
    const before = hpNow.get(ex.target) ?? ex.hp.final - ex.hp.delta;
    const value = last.get(ex.target) === i ? ex.hp.final : Math.max(0, before + ex.hp.delta);
    hpNow.set(ex.target, value);
    return value;
  });
}

/** Plays one exchange: lead (spotlight) → announce (card) → impact (it lands) → log (its line; the spotlight lets go). */
function pushExchange(
  beats: PlaybackBeat[], tick: number, ex: Exchange, hp: number | undefined, timing: PlaybackTiming,
  takeFeed: () => string[] | undefined, staggered: Set<string>,
): void {
  const spotlight: Spotlight = { lit: [...new Set([ex.actor, ex.target].filter((id): id is string => !!id))] };
  if (ex.actor) spotlight.actor = ex.actor;
  if (ex.target && ex.target !== ex.actor) spotlight.target = ex.target;

  beats.push({ tick, phase: 'attacks', step: 'lead', durationMs: timing.spotlightLeadMs, spotlight, feed: takeFeed() });
  const announce: PlaybackBeat = {
    tick, phase: 'attacks', step: 'announce', durationMs: ex.wasted ? timing.wastedMs : timing.announceMs, spotlight, announce: ex.card,
  };
  if (ex.wasted && ex.floats.length > 0) announce.floats = ex.floats;
  beats.push(announce);
  if (!ex.wasted) {
    const impact: PlaybackBeat = {
      tick, phase: 'attacks', step: 'impact', durationMs: timing.impactMs, spotlight, announce: ex.card, auras: ex.auras, floats: ex.floats,
    };
    if (hp !== undefined && ex.target) {
      impact.hp = { [ex.target]: hp };
      const atZero = hp === 0 && !ex.hp?.finishing;
      if (atZero && !staggered.has(ex.target)) {
        staggered.add(ex.target);
        impact.staggered = { [ex.target]: true };
      } else if (!atZero && staggered.has(ex.target)) {
        staggered.delete(ex.target);
        impact.staggered = { [ex.target]: false };
      }
    }
    if (ex.watchingOff) impact.watching = { [ex.watchingOff]: null };
    beats.push(impact);
  }
  beats.push({ tick, phase: 'attacks', step: 'log', durationMs: timing.betweenMs, feed: ex.feed });
}

/** Cells without repeats, in first-seen order. */
function uniqueCells(cells: readonly PositionDto[]): PositionDto[] {
  const seen = new Set<string>();
  return cells.filter(c => {
    const key = `${c.x},${c.y}`;
    if (seen.has(key)) return false;
    seen.add(key);
    return true;
  });
}

/** Leaving hiding (3C PR 4): AMBUSH! over each revealed combatant, whose token turns solid from this beat on. */
function addRevealCues(beat: PlaybackBeat, reveals: readonly RevealedResult[]): void {
  beat.floats = [...(beat.floats ?? []), ...reveals.map(r => ({ combatantId: r.combatantId, text: 'AMBUSH!', kind: 'reaction' as const }))];
  beat.hidden = { ...beat.hidden, ...Object.fromEntries(reveals.map(r => [r.combatantId, false])) };
}

/**
 * The beats of a round, in order. Each tick plays as: a pause, the camera framing the tick's walks and their paths drawn
 * (when anyone the viewer sees walks) → movement steps (with any reactions they provoked, 3B.6) → attacks and heals →
 * defeats → revives → effects (stabilize, conditions); after the last tick, the end of round:
 * periodic damage and healing (3B.4 PR 2), anyone that drops, the bleedout step (3B.5) and conditions
 * running out (3B.4). Defend's Guarded shows with the tick's first beat.
 * Attacks and heals within a tick are simultaneous (the rules net them together), but they play one exchange at a
 * time (`tickExchanges`, `pushExchange`): HP runs down hit by hit, and the tick's fallen go down together after them.
 *
 * @param conditionsBefore everyone's conditions as the round started, so chips can follow playback (3B.4).
 * @param fog a player's view of a fogged round (3C PR 2): enemies then come and go as the server says they were seen
 * (`visible` on the beats). Ignored unless the payload is `fogged`.
 * @param hpBefore everyone's HP as the round started, so HP can run down one hit at a time; without it, a target's HP
 * is worked back from the server's netted HP.
 */
export function buildTimeline(
  payload: ResolutionPayload,
  timing: PlaybackTiming = PLAYBACK_TIMING,
  conditionsBefore: Record<string, ActiveConditionDto[]> = {},
  fog?: FogView,
  hpBefore: Record<string, number> = {},
): PlaybackBeat[] {
  const beats: PlaybackBeat[] = [];
  // HP as shown so far (exchanges run it down one hit at a time), and who is at 0 but still acting this tick.
  const hpNow = new Map(Object.entries(hpBefore));
  const staggered = new Set<string>();
  const sight = payload.fogged && fog ? new SightTracker(fog) : null;
  const tracker = new ConditionTracker(conditionsBefore, payload);
  const severalTicks = payload.ticks.length > 1;
  // Bleedout rounds for anyone downed this round come from the server's end-of-round rows.
  const finalBleedout = new Map((payload.updatedCombatants ?? []).map(c => [c.id, c.bleedoutRoundsLeft ?? 0]));
  // Feed lines wait for the next beat, so they appear when the thing they describe happens.
  let pendingFeed: string[] = [`— Round ${payload.newRoundNumber - 1} Resolution —`];
  const takeFeed = (): string[] | undefined => {
    if (pendingFeed.length === 0) return undefined;
    const feed = pendingFeed;
    pendingFeed = [];
    return feed;
  };

  for (const tick of payload.ticks) {
    const t = tick.tickIndex;
    const beatsBefore = beats.length;
    if (severalTicks) pendingFeed.push(`Tick ${t + 1}`);

    // Defend's Guarded (3B.4) lands at the start of the tick: shown with the tick's first beat.
    const tickConditions = tick.conditions ?? [];
    const guards = tickConditions.filter(c => c.abilityId === null);
    const guardChanges: Record<string, ActiveConditionDto[]> = {};
    for (const g of guards) {
      const list = tracker.apply(g);
      if (list) guardChanges[g.targetId] = list;
    }
    pendingFeed.push(...guards.map(g => g.feedText));

    // Actions a condition stopped (3B.4 PR 3): Stunned / Rooted, said as the tick starts.
    const blocked = tick.blocked ?? [];
    pendingFeed.push(...blocked.map(b => b.feedText));

    // Prepared reactions (3B.6) start watching as the tick starts, before its movement: 👁 on the token from then on.
    const watchers = tick.watching ?? [];
    pendingFeed.push(...watchers.map(w => w.feedText));

    // Movement: one beat per cell, every mover stepping in lockstep (as the rules resolve it).
    const uses = tick.abilityUses ?? [];
    const abilityNameOf = (m: MovementResult) => m.abilityId
      ? uses.find(u => u.combatantId === m.combatantId && u.abilityId === m.abilityId)?.abilityName ?? m.abilityId
      : undefined;
    const reactions = tick.reactions ?? [];
    // The step a mover fell on: the reaction that dropped it. Not its path's length, which stops on the last free cell
    // it passed if it fell on an ally's cell (SPRINT_3M B2).
    const fallStep = (m: MovementResult) => Math.max(lastStep(m), ...reactions
      .filter(r => r.step > 0 && r.attack?.targetId === m.combatantId && r.attack.targetDefeated)
      .map(r => r.step));
    const sightings = tick.sightings ?? [];
    // Hiding (3C PR 4): a reveal at a movement step (a reaction fired from hiding) plays on that step; the rest after the movement.
    const reveals = tick.revealed ?? [];
    const steps = Math.max(0, ...tick.movements.map(m => m.stopReason === 'fell' ? fallStep(m) : lastStep(m)),
      ...reactions.map(r => r.step), ...sightings.flatMap(x => x.steps));
    sight?.startTick(tick);
    // An ability that moves its user (Dash, Charge) shows its name as the move starts.
    const movedByAbility = new Set(tick.movements.filter(m => m.abilityId && m.path.length > 1).map(m => m.combatantId));

    // Before anyone moves: a pause, the camera fits every walk the viewer will see, and the paths are drawn (held a
    // moment so they can be read). Then everyone glides together.
    const shownWalks = tick.movements.filter(m => m.path.length > 1 && (sight?.seesWholeWalk(m) ?? true));
    if (steps > 0 && shownWalks.length > 0) {
      beats.push({ tick: t, phase: 'frame', durationMs: timing.framePauseMs, feed: takeFeed() });
      beats.push({ tick: t, phase: 'frame', durationMs: timing.cameraMs, frame: uniqueCells(shownWalks.flatMap(m => m.path)) });
      const paths: Record<string, PositionDto[]> = {};
      for (const m of shownWalks) paths[m.combatantId] = [...(paths[m.combatantId] ?? []), ...m.path];
      beats.push({ tick: t, phase: 'paths', durationMs: timing.pathPreviewMs, paths });
    }

    // A mover a reaction dropped gets its line ("falls at") at the step it fell on, after the reaction's.
    pendingFeed.push(...tick.movements.filter(m => m.stopReason !== 'fell').map(m => movementFeedText(m, abilityNameOf(m))));
    if (steps > 0) {
      const stepMs = Math.min(timing.maxStepMs, Math.max(timing.minStepMs, Math.floor(timing.moveTotalMs / steps)));
      // Steps the board stops on for a reaction: movers slow into them and set off again after.
      const reactionSteps = new Set(reactions.filter(r => r.step > 0).map(r => r.step));
      for (let step = 1; step <= steps; step++) {
        const positions: Record<string, PositionDto> = {};
        const easing: Record<string, MoveEasing> = {};
        for (const m of tick.movements) {
          const at = cellAtStep(m, step);
          if (!at) continue;
          positions[m.combatantId] = at;
          const starts = step === 1 || reactionSteps.has(step - 1) || !cellAtStep(m, step - 1);
          const ends = reactionSteps.has(step) || !cellAtStep(m, step + 1) || (m.stopReason === 'fell' && fallStep(m) === step);
          easing[m.combatantId] = starts && ends ? 'in-out' : starts ? 'in' : ends ? 'out' : 'linear';
        }
        const stepReactions = reactions.filter(r => r.step === step);
        const stepReveals = reveals.filter(r => r.step === step);
        const fellHere = tick.movements.filter(m => m.stopReason === 'fell' && fallStep(m) === step);
        pendingFeed.push(...stepReveals.map(r => r.feedText), ...stepReactions.map(r => r.feedText),
          ...fellHere.map(m => movementFeedText(m)));
        const beat: PlaybackBeat = { tick: t, phase: 'movement', durationMs: stepMs, moveMs: stepMs, positions, easing, feed: takeFeed() };
        if (step === 1 && movedByAbility.size > 0)
          beat.floats = uses.filter(u => !u.wastedReason && movedByAbility.has(u.combatantId))
            .map(u => ({ combatantId: u.combatantId, text: u.abilityName, kind: 'ability' as const }));
        if (stepReactions.length > 0) addReactionCues(beat, stepReactions, tracker, finalBleedout, timing);
        for (const r of stepReactions) if (r.attack?.targetId && !r.attack.wasted) hpNow.set(r.attack.targetId, r.attack.targetNewHp);
        if (stepReveals.length > 0) addRevealCues(beat, stepReveals);
        sight?.applyStep(beat, step);
        beats.push(beat);
      }
    }

    // Leaving hiding by attacking (3C PR 4): "springs from hiding!" before the exchanges, AMBUSH! on the first beat after
    // the movement (below).
    const movementBeats = beats.length - beatsBefore;
    const phaseReveals = reveals.filter(r => r.step === 0);
    pendingFeed.push(...phaseReveals.map(r => r.feedText));

    // The tick's exchanges, one at a time (each attack, heal and attack trigger in the spotlight, with its card), in the
    // order the log has always listed them. The rules resolve them all at once: HP runs down hit by hit, anyone at 0
    // stays up "staggered" (and still acts), and everyone who fell goes down together after the last one.
    const heals = tick.heals ?? [];
    const exchanges = tickExchanges(tick, reactions, uses, movedByAbility);
    const runningHp = exchangeHp(exchanges, hpNow);
    exchanges.forEach((ex, i) => pushExchange(beats, t, ex, runningHp[i], timing, takeFeed, staggered));

    // Abilities that made no attacks or heals and didn't move their user (a condition, Hide): the name floats over the
    // user before its effects show.
    const quietUses = uses.filter(u => !u.wastedReason && !movedByAbility.has(u.combatantId)
      && !tick.attacks.some(a => a.attackerId === u.combatantId && a.abilityId === u.abilityId)
      && !heals.some(h => h.healerId === u.combatantId && h.abilityId === u.abilityId));
    if (quietUses.length > 0)
      beats.push({
        tick: t, phase: 'attacks', durationMs: timing.impactMs, feed: takeFeed(),
        floats: quietUses.map(u => ({ combatantId: u.combatantId, text: u.abilityName, kind: 'ability' as const })),
      });

    // Who fell this tick: Downed (bleeding out) or dead, together, with a card naming them.
    const fell: Record<string, StatusView> = {};
    const downFloats: FloatCue[] = [];
    const clearedConditions: Record<string, ActiveConditionDto[]> = {};
    const fallers: { name: string; downed: boolean }[] = [];
    for (const a of tick.attacks.filter(a => a.targetDefeated)) {
      const targetId = a.targetId;
      if (!targetId || fell[targetId]) continue;
      const status = toStatus(a.targetStatus, true);
      fell[targetId] = { status, bleedoutRoundsLeft: status === 'downed' ? finalBleedout.get(targetId) ?? 0 : 0 };
      if (status === 'downed') downFloats.push({ combatantId: targetId, text: 'DOWN', kind: 'damage' });
      if (tracker.clear(targetId)) clearedConditions[targetId] = []; // falling clears conditions (3B.4)
      if (!a.finishingBlow) fallers.push({ name: a.targetName ?? 'Someone', downed: status === 'downed' });
    }
    // The server's netted HP is what everyone ends the tick on.
    const settled: Record<string, number> = {};
    for (const a of tick.attacks) if (a.targetId && !a.wasted) settled[a.targetId] = a.targetNewHp;
    for (const h of heals) if (h.targetId && !h.wastedReason) settled[h.targetId] = h.targetNewHp;
    for (const [id, hp] of Object.entries(settled)) hpNow.set(id, hp);
    const unstaggered = Object.fromEntries([...staggered].map(id => [id, false]));
    staggered.clear();
    if (Object.keys(fell).length > 0) {
      const beat: PlaybackBeat = {
        tick: t, phase: 'defeats', durationMs: timing.defeatMs, statuses: fell, floats: downFloats, feed: takeFeed(),
        staggered: unstaggered,
      };
      if (fallers.length > 0) beat.announce = announceFalls(fallers);
      if (Object.keys(clearedConditions).length > 0) beat.conditions = clearedConditions;
      beats.push(beat);
    } else if (Object.keys(unstaggered).length > 0 && beats.length > beatsBefore) {
      // Healed back above 0 in the same tick: no longer staggered.
      const last = beats[beats.length - 1];
      last.staggered = { ...last.staggered, ...unstaggered };
    }

    // Back on their feet (3B.3): a heal revived someone who was down.
    const revived = heals.flatMap(h => h.revived && !h.wastedReason && h.targetId ? [h.targetId] : []);
    if (revived.length > 0) {
      const statuses: Record<string, StatusView> = {};
      for (const id of revived) statuses[id] = { status: 'standing', bleedoutRoundsLeft: 0 };
      beats.push({
        tick: t, phase: 'revives', durationMs: timing.reviveMs, statuses,
        auras: revived.map(id => ({ combatantId: id, kind: 'heal' as const })),
        floats: revived.map(id => ({ combatantId: id, text: 'UP', kind: 'heal' as const })),
        feed: takeFeed(),
      });
    }

    // Effects: stabilizes, then conditions from abilities (3B.4), then Call Outs (3C PR 3). Defend's Guarded showed at the start.
    const stabilizes = tick.effects.filter(e => e.effectType === 'stabilize');
    const abilityConditions = tickConditions.filter(c => c.abilityId !== null);
    const callOuts = tick.callOuts ?? [];
    const hides = tick.hides ?? [];
    if (stabilizes.length > 0 || abilityConditions.length > 0 || callOuts.length > 0 || hides.length > 0) {
      pendingFeed.push(...stabilizes.map(e => e.description), ...abilityConditions.map(c => c.feedText),
        ...callOuts.map(c => c.feedText), ...hides.map(h => h.feedText));
      const statuses: Record<string, StatusView> = {};
      const auras: AuraCue[] = [];
      const floats: FloatCue[] = [];
      const conditions: Record<string, ActiveConditionDto[]> = {};
      for (const c of abilityConditions) {
        const list = tracker.apply(c);
        if (list) {
          conditions[c.targetId] = list;
          const kind = c.harmful ? 'debuff' as const : 'buff' as const;
          if (!auras.some(a => a.combatantId === c.targetId && a.kind === kind)) auras.push({ combatantId: c.targetId, kind });
          floats.push({ combatantId: c.targetId, text: c.conditionName, kind });
        } else if (c.result === 'resisted') {
          floats.push({ combatantId: c.targetId, text: 'RESISTED', kind: 'miss' });
        } else if (c.wastedReason && c.wastedReason !== 'missed' && c.sourceId) {
          // A miss already showed MISS; anything else says why above whoever used it.
          floats.push({ combatantId: c.sourceId, text: wastedLabel(c.wastedReason), kind: 'wasted' });
        }
      }
      for (const e of stabilizes) {
        if (e.wastedReason || !e.targetCombatantId) {
          floats.push({ combatantId: e.combatantId, text: wastedLabel(e.wastedReason), kind: 'wasted' });
          continue;
        }
        statuses[e.targetCombatantId] = { status: 'stable', bleedoutRoundsLeft: 0 };
        auras.push({ combatantId: e.targetCombatantId, kind: 'stabilize' });
        floats.push({ combatantId: e.targetCombatantId, text: 'stabilized', kind: 'status' });
      }
      for (const c of callOuts) floats.push({ combatantId: c.callerId, text: '📣', kind: 'status' });
      // Hide (3C PR 4): 🫥 and a translucent token from now on, or "seen" over a hider an enemy was watching.
      const hidden: Record<string, boolean> = {};
      for (const h of hides) {
        if (h.success) {
          floats.push({ combatantId: h.combatantId, text: '🫥 HIDDEN', kind: 'status' });
          hidden[h.combatantId] = true;
        } else {
          floats.push({ combatantId: h.combatantId, text: wastedLabel('seen'), kind: 'wasted' });
        }
      }
      const beat: PlaybackBeat = { tick: t, phase: 'effects', durationMs: timing.effectMs, statuses, auras, floats, feed: takeFeed() };
      if (Object.keys(conditions).length > 0) beat.conditions = conditions;
      if (Object.keys(hidden).length > 0) beat.hidden = hidden;
      beats.push(beat);
    }

    // Spotting (3C PR 4) closes the tick: ❗ SPOTTED over whoever was found, visible to the spotter's side from now on.
    const spotted = tick.spotted ?? [];
    if (spotted.length > 0) {
      pendingFeed.push(...spotted.map(s => s.feedText));
      const beat: PlaybackBeat = {
        tick: t, phase: 'spotted', durationMs: timing.spottedMs, feed: takeFeed(),
        auras: spotted.map(s => ({ combatantId: s.hiddenId, kind: 'debuff' as const })),
        floats: spotted.map(s => ({ combatantId: s.hiddenId, text: '❗ SPOTTED', kind: 'reaction' as const })),
        hidden: Object.fromEntries(spotted.map(s => [s.hiddenId, false])),
      };
      for (const s of spotted) if (s.spotterId) sight?.show(beat, s.hiddenId);
      beats.push(beat);
    }

    // Nothing visible happened this tick (defends, idles): a short beat for it.
    if (beats.length === beatsBefore)
      beats.push({ tick: t, phase: 'idle', durationMs: timing.idleMs, feed: takeFeed() });

    // Fog (3C PR 2): who is in sight after the movement, from the tick's first beat after it (else its last).
    const afterMovement = beats[Math.min(beatsBefore + movementBeats, beats.length - 1)];
    if (sight) sight.applyAfterMovement(afterMovement);
    if (phaseReveals.length > 0) addRevealCues(afterMovement, phaseReveals);

    // A blocked action shows on the tick's first beat: ⛔ and the condition's name over the combatant.
    if (blocked.length > 0) {
      const first = beats[beatsBefore];
      const shown = [...new Map(blocked.map(b => [b.combatantId, b])).values()]; // once per combatant per tick
      first.auras = [...(first.auras ?? []), ...shown.map(b => ({ combatantId: b.combatantId, kind: 'debuff' as const }))];
      first.floats = [...(first.floats ?? []),
        ...shown.map(b => ({ combatantId: b.combatantId, text: `⛔ ${b.conditionName.toUpperCase()}`, kind: 'debuff' as const }))];
    }

    // A watcher's 👁 badge goes on with the tick's first beat (a reaction that fires on that very beat takes it off again).
    if (watchers.length > 0) {
      const first = beats[beatsBefore];
      first.watching = { ...Object.fromEntries(watchers.map(w => [w.combatantId, w.abilityName])), ...first.watching };
      first.floats = [...(first.floats ?? []),
        ...watchers.map(w => ({ combatantId: w.combatantId, text: `👁 ${w.abilityName}`, kind: 'status' as const }))];
    }

    // Guarded shows as the tick starts: on its first beat, with a short cue over the defender.
    if (guards.length > 0) {
      const first = beats[beatsBefore];
      first.conditions = { ...guardChanges, ...first.conditions };
      first.auras = [...(first.auras ?? []), ...Object.keys(guardChanges).map(id => ({ combatantId: id, kind: 'buff' as const }))];
      first.floats = [...(first.floats ?? []), ...guards.map(g => ({ combatantId: g.targetId, text: g.conditionName, kind: 'buff' as const }))];
    }
  }

  const lastTick = Math.max(0, payload.ticks.length - 1);
  let endOfRoundHeading = false;
  const endOfRound = () => {
    if (!endOfRoundHeading) pendingFeed.push('End of round');
    endOfRoundHeading = true;
  };

  // End of round, first: prepared reactions that never fired (3B.6). No refund; the badge comes off.
  const unused = payload.unusedReactions ?? [];
  if (unused.length > 0) {
    endOfRound();
    pendingFeed.push(...unused.map(u => u.feedText));
    beats.push({
      tick: lastTick, phase: 'unused', durationMs: timing.unusedMs, feed: takeFeed(),
      floats: unused.map(u => ({ combatantId: u.combatantId, text: '👁 unused', kind: 'status' as const })),
      watching: Object.fromEntries(unused.map(u => [u.combatantId, null])),
    });
  }

  // Then conditions' periodic damage and healing, netted per combatant (3B.4 PR 2).
  const periodic = payload.periodic ?? [];
  if (periodic.length > 0) {
    endOfRound();
    pendingFeed.push(...periodic.map(p => p.feedText));
    const auras: AuraCue[] = [];
    const floats: FloatCue[] = [];
    const hp: Record<string, number> = {};
    for (const p of periodic) {
      const kind: AuraKind = p.kind === 'heal' ? 'heal' : 'hurt';
      if (!auras.some(a => a.combatantId === p.combatantId && a.kind === kind)) auras.push({ combatantId: p.combatantId, kind });
      floats.push(p.kind === 'heal'
        ? { combatantId: p.combatantId, text: `+${p.amount}`, kind: 'heal' }
        : { combatantId: p.combatantId, text: `${periodicIcon(p.tags)}-${p.amount}`, kind: 'periodic' });
      hp[p.combatantId] = p.newHp;
    }
    beats.push({ tick: lastTick, phase: 'periodic', durationMs: timing.periodicMs, auras, floats, hp, feed: takeFeed() });

    // Anyone it dropped falls now, as in a tick: Downed (their bleedout starts next round) or dead.
    const fell: Record<string, StatusView> = {};
    const downFloats: FloatCue[] = [];
    const cleared: Record<string, ActiveConditionDto[]> = {};
    for (const p of periodic.filter(p => p.fell)) {
      if (fell[p.combatantId]) continue;
      const status = toStatus(p.status, true);
      fell[p.combatantId] = { status, bleedoutRoundsLeft: status === 'downed' ? finalBleedout.get(p.combatantId) ?? 0 : 0 };
      if (status === 'downed') downFloats.push({ combatantId: p.combatantId, text: 'DOWN', kind: 'damage' });
      if (tracker.clear(p.combatantId)) cleared[p.combatantId] = [];
    }
    if (Object.keys(fell).length > 0) {
      const beat: PlaybackBeat = { tick: lastTick, phase: 'defeats', durationMs: timing.defeatMs, statuses: fell, floats: downFloats };
      if (Object.keys(cleared).length > 0) beat.conditions = cleared;
      beats.push(beat);
    }
  }

  // End of round: bleedout countdowns tick, and anyone at 0 dies (3B.5).
  const bleeding = payload.endOfRound ?? [];
  if (bleeding.length > 0) {
    endOfRound();
    pendingFeed.push(...bleeding.map(b => b.feedText));
    const statuses: Record<string, StatusView> = {};
    const floats: FloatCue[] = [];
    for (const b of bleeding) {
      statuses[b.combatantId] = b.died ? { status: 'dead', bleedoutRoundsLeft: 0 } : { status: 'downed', bleedoutRoundsLeft: b.roundsLeft };
      floats.push(b.died
        ? { combatantId: b.combatantId, text: 'bled out', kind: 'damage' }
        : { combatantId: b.combatantId, text: `bleeding: ${b.roundsLeft}`, kind: 'status' });
    }
    beats.push({ tick: lastTick, phase: 'bleedout', durationMs: timing.bleedoutMs, statuses, floats, feed: takeFeed() });
  }

  // End of round: conditions that ran out go (3B.4); chips end on the server's lists.
  const expired = payload.expiredConditions ?? [];
  if (expired.length > 0) {
    endOfRound();
    pendingFeed.push(...expired.map(x => x.feedText));
    const conditions: Record<string, ActiveConditionDto[]> = {};
    for (const u of payload.updatedCombatants ?? [])
      if (expired.some(x => x.combatantId === u.id)) conditions[u.id] = u.conditions ?? [];
    beats.push({ tick: lastTick, phase: 'expiries', durationMs: timing.expiryMs, conditions, feed: takeFeed() });
  }

  if (pendingFeed.length > 0)
    beats.push({ tick: lastTick, phase: 'idle', durationMs: timing.idleMs, feed: takeFeed() });

  // Who each beat involves, once every cue is on it, for the camera to follow (SPRINT_3M M4).
  for (const beat of beats) {
    const focus = beatFocus(beat);
    if (focus.length > 0) beat.focus = focus;
  }
  return beats;
}
