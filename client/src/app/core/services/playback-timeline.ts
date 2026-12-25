import {
  AbilityUseResult, ActiveConditionDto, AttackResult, ConditionDto, ConditionResult, MovementResult, PeriodicResultDto, PositionDto,
  ReactionResult, ResolutionPayload, RevealedResult, SightingDto, StaminaChangeDto, TickResult,
} from '../../contracts/hub-contracts.generated';
import { CombatantStatus, toStatus } from '../../state/encounter/encounter.model';
import {
  Announcement, announceAttack, announceBleedout, announceCallOut, announceConditions, announceEscape, announceExpiries, announceFalls,
  announceHeal, announceHide, announceMultiAttack, announcePeriodic, announceReaction, announceSpotted, announceStabilize, announceTrigger,
  announceWastedAbility,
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
   * AMBUSH! / ❗ SPOTTED over someone leaving hiding (3C PR 4); stamina: got back at the end of the round.
   */
  kind: 'damage' | 'miss' | 'wasted' | 'status' | 'ability' | 'heal' | 'buff' | 'debuff' | 'periodic' | 'reaction' | 'stamina';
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
    case 'target_escaped': return 'got away';
    case 'fell': return 'went down first';
    case 'not_on_edge': return 'not at the edge';
    default: return 'wasted';
  }
}

/**
 * `reaction`: a reaction during movement (an opportunity attack, Brace, Overwatch), played while the walk waits at the
 * step it fired on (3B.6).
 */
export type PlaybackPhase =
  'frame' | 'paths' | 'movement' | 'reaction' | 'attacks' | 'defeats' | 'revives' | 'effects' | 'spotted' | 'periodic'
  | 'bleedout' | 'expiries' | 'unused' | 'idle';

/**
 * One exchange (an attack, a heal, a reaction, a condition, a Stabilize, a Hide, a spot, an end-of-round effect…) plays
 * as four beats: `lead` lights who's involved and dims the rest, `announce` shows its card, `impact` lands it (auras,
 * numbers, HP, statuses), `log` puts its line in the feed and lets go.
 */
export type ExchangeStep = 'lead' | 'announce' | 'impact' | 'log';

/**
 * Who an exchange involves: lit, with everyone else dimmed. The actor gets a gold ring, its targets a red one, or a
 * green one when it helps them (`helps`: a heal, a buff, a Stabilize).
 */
export interface Spotlight {
  lit: string[];
  actor?: string;
  targets?: string[];
  helps?: boolean;
}

export interface PlaybackBeat {
  /** 0-based tick this beat belongs to. */
  tick: number;
  phase: PlaybackPhase;
  /** Which part of an exchange this beat is. */
  step?: ExchangeStep;
  /**
   * Whose action in this tick has now played out (an exchange's `log` beat names its actor): the round timeline shows
   * that slot's outcome from here on, not before.
   */
  acted?: string[];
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
  /** Who leaves the map at this beat (SPRINT_H2_2 E8): the token slides one cell off the board and fades (over `moveMs`). */
  exits?: string[];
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
  /** Stamina revealed at this beat (stamina rules, SPRINT_STAMINA_PROTOTYPE P6). */
  stamina?: Record<string, number>;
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
  /** How long the card of a wasted action (out of reach, on cooldown…) is read; it has no impact beat. */
  wastedMs: number;
  /** Hold for a tick with nothing to show (defend, idle, only wasted attacks). */
  idleMs: number;
  /** Hold while defeated tokens fade (and a tick's fallen are named on a card). */
  defeatMs: number;
  /** Hold while revived tokens get back up (3B.3). */
  reviveMs: number;
  /** Hold for the end-of-round card naming the conditions that run out (3B.4). */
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
  wastedMs: 900,
  idleMs: 400,
  defeatMs: 1000,
  reviveMs: 900,
  expiryMs: 1400,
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
  // Off the map (SPRINT_H2_2 E4).
  for (const tick of ticks)
    for (const e of tick.escapes ?? [])
      if (!e.wastedReason) delete end[e.combatantId];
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
 * A change to one combatant's HP (damage negative), the server's netted HP, and whether it finished off someone down.
 */
interface HpChange {
  target: string;
  delta: number;
  final: number;
  finishing: boolean;
}

/** One exchange of a tick, ready to play: who, its card, its line, and what lands. */
interface Exchange {
  actor: string | null;
  /** Who it's done to (lit, red ring); several for one ability's conditions. */
  targets: string[];
  /** Also lit, without a ring (enemies a Call Out reports). */
  others?: string[];
  card: Announcement;
  feed: string[];
  /** Nothing was rolled (out of reach, on cooldown, …): the card says why and nothing lands. */
  wasted: boolean;
  /**
   * The changes to its targets' HP, in the order they land: several for an ability that attacks several targets at once
   * (Twin Shot, Cleave, Volley), which plays as one exchange.
   */
  hp: HpChange[];
  auras: AuraCue[];
  floats: FloatCue[];
  /** Anything else that lands with it: statuses, conditions, Hidden, someone leaving the map. */
  cues?: Pick<PlaybackBeat, 'statuses' | 'conditions' | 'hidden' | 'exits' | 'moveMs'>;
  /** A prepared reaction that fired: its 👁 badge comes off. */
  watchingOff?: string;
  /** Stamina it knocks out of its targets (stamina rules). */
  staminaLoss?: { target: string; amount: number }[];
  /** Set once played: the beat it lands on and the one its line goes in the log with. */
  played?: { land: PlaybackBeat; log: PlaybackBeat };
}

/** The pieces of an exchange most builders start from. */
function exchange(actor: string | null, targets: readonly (string | null)[], card: Announcement, feed: readonly string[]): Exchange {
  return {
    actor, targets: targets.filter((id): id is string => !!id && id !== actor), card, feed: [...feed],
    wasted: card.tone === 'wasted', auras: [], floats: [], hp: [],
  };
}

/**
 * The auras, numbers and HP of an attack landing (a tick's attack or a reaction's), added to its exchange. `alone`: the
 * exchange is this attack (a wasted one then wastes the exchange); false for one target of a multi-target ability.
 */
function landAttack(ex: Exchange, a: AttackResult, damageText: (damage: number) => string, alone = true): void {
  if (a.wasted) {
    if (alone) ex.wasted = true;
    if (a.attackerId) ex.floats.push({ combatantId: a.attackerId, text: wastedLabel(a.wastedReason), kind: 'wasted' });
    return;
  }
  // A shot into the fog (3C PR 2): only hit or miss, said above the attacker.
  if (!a.targetId) {
    if (a.attackerId) ex.floats.push({ combatantId: a.attackerId, text: a.hit ? '🌫 hit' : '🌫 miss', kind: 'miss' });
    return;
  }
  if (a.hit || a.damage > 0) ex.auras.push({ combatantId: a.targetId, kind: 'hurt' });
  if (a.defended === 'blocked') ex.auras.push({ combatantId: a.targetId, kind: 'buff' }); // the parry's shield
  if (a.staminaDamage) (ex.staminaLoss ??= []).push({ target: a.targetId, amount: a.staminaDamage });
  // From an enemy the viewer can't see (3C PR 2): a red edge flash, and the number says where it came from.
  if (!a.attackerId) ex.auras.push({ combatantId: a.targetId, kind: 'fog' });
  if (a.defended) ex.floats.push({ combatantId: a.targetId, text: `${a.defended.toUpperCase()}${a.damage > 0 ? ` -${a.damage}` : ''}`, kind: a.damage > 0 ? 'damage' : 'miss' });
  else if (!a.hit) ex.floats.push({ combatantId: a.targetId, text: 'MISS', kind: 'miss' });
  else if (a.finishingBlow) ex.floats.push({ combatantId: a.targetId, text: 'finished', kind: 'damage' });
  else ex.floats.push({ combatantId: a.targetId, text: a.attackerId ? damageText(a.damage) : `⚔ -${a.damage} from the fog`, kind: 'damage' });
  ex.hp.push({ target: a.targetId, delta: (a.hit || a.defended) && !a.finishingBlow ? -a.damage : 0, final: a.targetNewHp, finishing: a.finishingBlow });
}

/**
 * A tick's exchanges after its movement, in the order they play (and the log lists them): refused abilities, attack
 * triggers (Parry, Intercept), attacks, heals.
 */
function tickExchanges(
  tick: TickResult, reactions: readonly ReactionResult[], uses: readonly AbilityUseResult[], movedByAbility: ReadonlySet<string>,
): Exchange[] {
  const abilityName = abilityNames(uses);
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
  for (const u of uses.filter(u => u.wastedReason && !movedByAbility.has(u.combatantId))) {
    const ex = exchange(u.combatantId, [], announceWastedAbility(u.combatantName, u.abilityName, u.wastedReason), [u.feedText]);
    ex.floats = wastedFloat(u.combatantId, u.wastedReason);
    list.push(ex);
  }

  // Attack triggers (3B.6 PR 3) fire after the movement, before the attacks roll. Parry: a shield (blue) aura. Intercept:
  // the attack lands on the interceptor, so its own exchange shows that.
  for (const r of reactions.filter(r => r.step === 0)) {
    const reactorId = r.reactorId;
    const intercepting = !r.attack && tick.attacks.some(a => a.interceptedFromId && a.targetId === reactorId);
    const ex = exchange(reactorId, [r.triggerId], announceTrigger(r), [r.feedText]);
    if (reactorId && !intercepting) ex.auras.push({ combatantId: reactorId, kind: 'buff' });
    if (reactorId) ex.floats.push({ combatantId: reactorId, text: reactionLabel(r), kind: 'reaction' });
    ex.watchingOff = reactorId ?? undefined;
    list.push(ex);
  }

  for (const attacks of attackGroups(tick.attacks)) {
    const a = attacks[0];
    const name = abilityName(a.attackerId, a.abilityId);
    // An ability that attacks several targets at once (Twin Shot, Cleave, Volley) is one exchange: every target lit, one
    // card with each target's roll and outcome, everything landing together.
    const card = attacks.length > 1 ? announceMultiAttack(attacks, name) : announceAttack(a, name);
    const ex = exchange(a.attackerId, attacks.map(x => x.targetId), card, attacks.map(x => x.feedText));
    list.push(ex);
    const landed = attacks.filter(x => !x.wasted);
    if (landed.length > 0) {
      nameFloat(ex, a.attackerId, a.abilityId);
      if (a.attackerId) ex.auras.push({ combatantId: a.attackerId, kind: landed.some(x => x.hit) ? 'hit' : 'miss' });
    }
    for (const x of attacks) landAttack(ex, x, damage => `-${damage}`, attacks.length === 1);
    if (attacks.length > 1) ex.wasted = landed.length === 0;
  }

  for (const h of tick.heals ?? []) {
    const ex = exchange(h.healerId, [h.targetId], announceHeal(h, abilityName(h.healerId, h.abilityId)), [h.feedText]);
    list.push(ex);
    if (h.wastedReason) {
      ex.floats = wastedFloat(h.healerId, h.wastedReason);
      continue;
    }
    nameFloat(ex, h.healerId, h.abilityId);
    if (!h.targetId) continue; // healing someone out of sight (3C PR 2): nothing more to show
    ex.auras.push({ combatantId: h.targetId, kind: 'heal' });
    ex.floats.push({ combatantId: h.targetId, text: `+${h.amount}`, kind: 'heal' });
    ex.hp.push({ target: h.targetId, delta: h.amount, final: h.targetNewHp, finishing: false });
  }
  return list;
}

/**
 * A tick's attacks as exchanges, in log order: one attack each, except that the attacks of one ability use (the same
 * attacker and ability; each combatant acts once per tick) play together, where the first of them was.
 */
function attackGroups(attacks: readonly AttackResult[]): AttackResult[][] {
  const groups: AttackResult[][] = [];
  const byUse = new Map<string, AttackResult[]>();
  for (const a of attacks) {
    const key = a.attackerId && a.abilityId ? `${a.attackerId}|${a.abilityId}` : null;
    const group = key ? byUse.get(key) : undefined;
    if (group) {
      group.push(a);
      continue;
    }
    const fresh = [a];
    groups.push(fresh);
    if (key) byUse.set(key, fresh);
  }
  return groups;
}

/** "Power Strike" for a user and ability id, from the tick's ability uses (the id if it isn't there). */
function abilityNames(uses: readonly AbilityUseResult[]): (userId: string | null, abilityId: string | null) => string | undefined {
  return (userId, abilityId) => abilityId
    ? uses.find(u => u.combatantId === userId && u.abilityId === abilityId)?.abilityName ?? abilityId
    : undefined;
}

/** A reaction's label over the reactor: OPPORTUNITY, or the prepared ability's name (⚡ BRACE, ⚡ PARRY…). */
function reactionLabel(r: ReactionResult): string {
  return r.kind === 'opportunity' ? 'OPPORTUNITY' : `⚡ ${(r.abilityName ?? r.abilityId ?? '').toUpperCase()}`;
}

/**
 * The reactions at one movement step (3B.6: opportunity attacks, Brace, Overwatch), each an exchange on the mover. They
 * resolve as one batch at that step, so a mover they drop falls right there, with the last of them (and stops walking).
 */
function reactionExchanges(
  stepReactions: readonly ReactionResult[], fellHere: readonly MovementResult[], tracker: ConditionTracker,
  finalBleedout: Map<string, number>,
): Exchange[] {
  const list = stepReactions.map(r => {
    const ex = exchange(r.reactorId, [r.triggerId], announceReaction(r), [r.feedText]);
    if (r.reactorId) {
      ex.auras.push({ combatantId: r.reactorId, kind: 'lunge' });
      ex.floats.push({ combatantId: r.reactorId, text: reactionLabel(r), kind: 'reaction' });
      if (r.kind === 'prepared') ex.watchingOff = r.reactorId; // it fired: no longer watching (SPRINT_3B6 X9)
    }
    if (r.attack) landAttack(ex, r.attack, damage => `⚔ -${damage}`);
    return ex;
  });
  // The fall lands with the last reaction on that mover; its "falls at" line goes in the log after it.
  const fallen = new Set<string>();
  for (let i = stepReactions.length - 1; i >= 0; i--) {
    const a = stepReactions[i].attack;
    const id = a?.targetId;
    if (!a || !id || a.wasted || !a.targetDefeated || fallen.has(id)) continue;
    fallen.add(id);
    const ex = list[i];
    const status = toStatus(a.targetStatus, true);
    ex.cues = { statuses: { [id]: { status, bleedoutRoundsLeft: status === 'downed' ? finalBleedout.get(id) ?? 0 : 0 } } };
    if (status === 'downed') ex.floats.push({ combatantId: id, text: 'DOWN', kind: 'damage' });
    if (tracker.clear(id)) ex.cues.conditions = { [id]: [] };
    ex.feed.push(...fellHere.filter(m => m.combatantId === id).map(m => movementFeedText(m)));
  }
  return list;
}

/**
 * A tick's effects (after its attacks, falls and revives), each an exchange: stabilizes (3B.5), each ability's conditions
 * on all its targets at once (3B.4; one that needed a hit and missed was already shown as a MISS, so it only adds its
 * line), Call Outs (3C PR 3), Hides (3C PR 4) and Escapes (H2.2).
 */
function effectExchanges(
  tick: TickResult, uses: readonly AbilityUseResult[], tracker: ConditionTracker, missedLines: string[],
): Exchange[] {
  const abilityName = abilityNames(uses);
  const list: Exchange[] = [];

  for (const e of tick.effects.filter(e => e.effectType === 'stabilize')) {
    const ex = exchange(e.combatantId, [e.targetCombatantId], announceStabilize(e.description, e.wastedReason), [e.description]);
    list.push(ex);
    if (e.wastedReason || !e.targetCombatantId) {
      ex.wasted = true;
      ex.floats.push({ combatantId: e.combatantId, text: wastedLabel(e.wastedReason), kind: 'wasted' });
      continue;
    }
    ex.cues = { statuses: { [e.targetCombatantId]: { status: 'stable', bleedoutRoundsLeft: 0 } } };
    ex.auras.push({ combatantId: e.targetCombatantId, kind: 'stabilize' });
    ex.floats.push({ combatantId: e.targetCombatantId, text: 'stabilized', kind: 'status' });
  }

  // One exchange per ability use: every condition it put (or failed to put) on its targets.
  const groups = new Map<string, ConditionResult[]>();
  for (const c of (tick.conditions ?? []).filter(c => c.abilityId !== null)) {
    if (c.wastedReason === 'missed') {
      missedLines.push(c.feedText);
      continue;
    }
    const key = `${c.sourceId}|${c.abilityId}`;
    groups.set(key, [...(groups.get(key) ?? []), c]);
  }
  for (const results of groups.values()) {
    const first = results[0];
    const card = announceConditions(results, abilityName(first.sourceId, first.abilityId));
    const ex = exchange(first.sourceId, results.map(r => r.targetId), card, results.map(r => r.feedText));
    list.push(ex);
    const conditions: Record<string, ActiveConditionDto[]> = {};
    for (const c of results) {
      const changed = tracker.apply(c);
      if (changed) {
        conditions[c.targetId] = changed;
        const kind = c.harmful ? 'debuff' as const : 'buff' as const;
        if (!ex.auras.some(a => a.combatantId === c.targetId && a.kind === kind)) ex.auras.push({ combatantId: c.targetId, kind });
        ex.floats.push({ combatantId: c.targetId, text: c.conditionName, kind });
      } else if (c.result === 'resisted') {
        ex.floats.push({ combatantId: c.targetId, text: 'RESISTED', kind: 'miss' });
      } else if (c.wastedReason && c.sourceId) {
        ex.floats.push({ combatantId: c.sourceId, text: wastedLabel(c.wastedReason), kind: 'wasted' });
      }
    }
    ex.wasted = card.tone === 'wasted';
    if (Object.keys(conditions).length > 0) ex.cues = { conditions };
  }

  for (const c of tick.callOuts ?? []) {
    const ex = exchange(c.callerId, [], announceCallOut(c), [c.feedText]);
    ex.others = c.reported.map(e => e.combatantId);
    ex.floats.push({ combatantId: c.callerId, text: '📣', kind: 'status' });
    list.push(ex);
  }

  // Hide (3C PR 4): 🫥 and a translucent token from now on, or "seen" over a hider an enemy was watching.
  for (const h of tick.hides ?? []) {
    const ex = exchange(h.combatantId, [], announceHide(h), [h.feedText]);
    if (h.success) {
      ex.floats.push({ combatantId: h.combatantId, text: '🫥 HIDDEN', kind: 'status' });
      ex.cues = { hidden: { [h.combatantId]: true } };
    } else {
      ex.floats.push({ combatantId: h.combatantId, text: wastedLabel('seen'), kind: 'wasted' });
    }
    list.push(ex);
  }

  // Escape (SPRINT_H2_2 E8), last as in the rules: the token leaves the board, or why it couldn't.
  for (const e of tick.escapes ?? []) {
    const ex = exchange(e.combatantId, [], announceEscape(e), [e.feedText]);
    if (e.wastedReason) {
      ex.floats.push({ combatantId: e.combatantId, text: wastedLabel(e.wastedReason), kind: 'wasted' });
    } else {
      ex.floats.push({ combatantId: e.combatantId, text: '🏃', kind: 'status' });
      ex.watchingOff = e.combatantId;
      const cleared = tracker.clear(e.combatantId);
      ex.cues = {
        exits: [e.combatantId], moveMs: EXIT_MS, statuses: { [e.combatantId]: { status: 'escaped', bleedoutRoundsLeft: 0 } },
        hidden: { [e.combatantId]: false },
        ...(cleared ? { conditions: { [e.combatantId]: [] } } : {}),
      };
    }
    list.push(ex);
  }
  return list;
}

/** How long an escaping token takes to slide off the board. */
const EXIT_MS = 400;

/** The cell one step off the board next to an edge cell: straight out, diagonally from a corner. */
export function offBoard(p: PositionDto, width: number, height: number): PositionDto {
  const out = (v: number, size: number) => v === 0 ? -1 : v === size - 1 ? size : v;
  return { x: out(p.x, width), y: out(p.y, height) };
}

/**
 * The HP to show after each exchange, by target: the target's running HP plus the change (never below 0), and on the
 * last change touching a target, the server's netted HP, so the tick always ends where the rules put it.
 */
function exchangeHp(exchanges: readonly Exchange[], hpNow: Map<string, number>): (Record<string, number> | undefined)[] {
  const last = new Map<string, string>();
  exchanges.forEach((ex, i) => ex.hp.forEach((h, j) => last.set(h.target, `${i}:${j}`)));
  return exchanges.map((ex, i) => {
    if (ex.hp.length === 0) return undefined;
    const shown: Record<string, number> = {};
    ex.hp.forEach((h, j) => {
      const before = hpNow.get(h.target) ?? h.final - h.delta;
      const value = last.get(h.target) === `${i}:${j}` ? h.final : Math.max(0, before + h.delta);
      hpNow.set(h.target, value);
      shown[h.target] = value;
    });
    return shown;
  });
}

/**
 * Plays one exchange: lead (spotlight) → announce (card) → impact (it lands) → log (its line; the spotlight lets go).
 * A wasted one has no impact. `staggered` (null: no staggering here, e.g. a reaction's fall is immediate) follows who
 * is at 0 but still up. Returns the impact beat, if any.
 */
function pushExchange(
  beats: PlaybackBeat[], tick: number, phase: PlaybackPhase, ex: Exchange, hp: Record<string, number> | undefined,
  timing: PlaybackTiming,
  takeFeed: () => string[] | undefined, staggered: Set<string> | null,
): PlaybackBeat | undefined {
  const targets = [...new Set(ex.targets)];
  const spotlight: Spotlight = { lit: [...new Set([ex.actor, ...targets, ...ex.others ?? []].filter((id): id is string => !!id))] };
  if (ex.actor) spotlight.actor = ex.actor;
  if (targets.length > 0) spotlight.targets = targets;
  if (targets.length > 0 && (ex.card.tone === 'heal' || ex.card.tone === 'buff')) spotlight.helps = true;

  beats.push({ tick, phase, step: 'lead', durationMs: timing.spotlightLeadMs, spotlight, feed: takeFeed() });
  const announce: PlaybackBeat = {
    tick, phase, step: 'announce', durationMs: ex.wasted ? timing.wastedMs : timing.announceMs, spotlight, announce: ex.card,
  };
  if (ex.wasted && ex.floats.length > 0) announce.floats = ex.floats;
  beats.push(announce);
  let impact: PlaybackBeat | undefined;
  if (!ex.wasted) {
    impact = { tick, phase, step: 'impact', durationMs: timing.impactMs, spotlight, announce: ex.card, auras: ex.auras, floats: ex.floats, ...ex.cues };
    if (hp !== undefined && ex.hp.length > 0) {
      impact.hp = { ...hp };
      for (const [target, value] of Object.entries(hp)) {
        const atZero = value === 0 && !ex.hp.some(h => h.target === target && h.finishing);
        if (staggered && atZero && !staggered.has(target)) {
          staggered.add(target);
          impact.staggered = { ...impact.staggered, [target]: true };
        } else if (staggered && !atZero && staggered.has(target)) {
          staggered.delete(target);
          impact.staggered = { ...impact.staggered, [target]: false };
        }
      }
    }
    if (ex.watchingOff) impact.watching = { [ex.watchingOff]: null };
    beats.push(impact);
  }
  const log: PlaybackBeat = { tick, phase, step: 'log', durationMs: timing.betweenMs, feed: ex.feed };
  if (ex.actor) log.acted = [ex.actor];
  beats.push(log);
  ex.played = { land: impact ?? announce, log };
  return impact;
}

/**
 * A tick's stamina (stamina rules, SPRINT_STAMINA_PROTOTYPE P6) on the beats it already has: an actor pays as its exchange
 * lands, each hit, block and dodge takes its share, and the last exchange that involves someone ends on the server's number
 * and says WINDED or STAGGERED over them. Anyone no exchange involved (a Dash) changes on the tick's last beat. Stamina
 * from Hold Fast (`restores`, by combatant) comes first, on `restoreBeat`, and the rest runs down from there.
 */
function addStaminaCues(
  changes: readonly StaminaChangeDto[], exchanges: readonly Exchange[], lastBeat: PlaybackBeat,
  restores: ReadonlyMap<string, number>, restoreBeat: PlaybackBeat | null,
): void {
  for (const c of changes) {
    const lossIn = (ex: Exchange) => (ex.staminaLoss ?? []).filter(l => l.target === c.combatantId).reduce((n, l) => n + l.amount, 0);
    const involved = exchanges.filter(ex => ex.played && (ex.actor === c.combatantId || lossIn(ex) > 0));
    const start = c.before + (restores.get(c.combatantId) ?? 0);
    if (restoreBeat && restores.has(c.combatantId)) {
      restoreBeat.stamina = { ...restoreBeat.stamina, [c.combatantId]: start };
      if (start === c.stamina) continue; // nothing else changed it
    }
    let cost = Math.max(0, start - c.stamina - involved.reduce((n, ex) => n + lossIn(ex), 0));
    let running = start;
    for (const ex of involved.slice(0, -1)) {
      running -= lossIn(ex);
      if (ex.actor === c.combatantId) { running -= cost; cost = 0; }
      const land = ex.played!.land;
      land.stamina = { ...land.stamina, [c.combatantId]: Math.max(c.stamina, running) };
    }
    const { land, log } = involved[involved.length - 1]?.played ?? { land: lastBeat, log: lastBeat };
    land.stamina = { ...land.stamina, [c.combatantId]: c.stamina };
    if (c.winded || c.staggered)
      land.floats = [...(land.floats ?? []), { combatantId: c.combatantId, text: c.staggered ? 'STAGGERED' : 'WINDED', kind: 'damage' }];
    if (c.feedText) log.feed = [...(log.feed ?? []), c.feedText];
  }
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

    const played: Exchange[] = [];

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
    // Stamina given back as the tick starts (Hold Fast, stamina rules): its own beat, before anyone moves or strikes.
    const restoring = uses.filter(u => u.staminaRestored != null);
    let restoreBeat: PlaybackBeat | null = null;
    if (restoring.length > 0) {
      pendingFeed.push(...restoring.map(u => u.feedText));
      restoreBeat = {
        tick: t, phase: 'attacks', durationMs: timing.impactMs, feed: takeFeed(),
        auras: restoring.map(u => ({ combatantId: u.combatantId, kind: 'buff' as const })),
        floats: restoring.map(u => ({
          combatantId: u.combatantId, text: u.staminaRestored ? `${u.abilityName} +${u.staminaRestored} stamina` : u.abilityName, kind: 'stamina' as const,
        })),
      };
      beats.push(restoreBeat);
    }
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
        pendingFeed.push(...stepReveals.map(r => r.feedText));
        const beat: PlaybackBeat = { tick: t, phase: 'movement', durationMs: stepMs, moveMs: stepMs, positions, easing, feed: takeFeed() };
        if (step === 1 && movedByAbility.size > 0)
          beat.floats = uses.filter(u => !u.wastedReason && movedByAbility.has(u.combatantId))
            .map(u => ({ combatantId: u.combatantId, text: u.abilityName, kind: 'ability' as const }));
        if (stepReveals.length > 0) addRevealCues(beat, stepReveals);
        sight?.applyStep(beat, step);
        beats.push(beat);

        // Reactions at this step (3B.6): the walk has eased to a stop; each plays as an exchange, then everyone walks on.
        if (stepReactions.length > 0) {
          const list = reactionExchanges(stepReactions, fellHere, tracker, finalBleedout);
          const hps = exchangeHp(list, hpNow);
          list.forEach((ex, i) => pushExchange(beats, t, 'reaction', ex, hps[i], timing, takeFeed, null));
          played.push(...list);
        }
        // A fall the viewer saw no reaction for (fog): its line still goes in the log.
        const told = new Set(stepReactions.flatMap(r => r.attack?.targetDefeated && r.attack.targetId ? [r.attack.targetId] : []));
        pendingFeed.push(...fellHere.filter(m => !told.has(m.combatantId)).map(m => movementFeedText(m)));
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
    exchanges.forEach((ex, i) => pushExchange(beats, t, 'attacks', ex, runningHp[i], timing, takeFeed, staggered));
    played.push(...exchanges);

    // Abilities with nothing else to show them (no attacks, heals, conditions or Hide, and their user didn't move): the
    // name floats over the user.
    const quietUses = uses.filter(u => !u.wastedReason && u.staminaRestored == null && !movedByAbility.has(u.combatantId)
      && !tick.attacks.some(a => a.attackerId === u.combatantId && a.abilityId === u.abilityId)
      && !heals.some(h => h.healerId === u.combatantId && h.abilityId === u.abilityId)
      && !tickConditions.some(c => c.sourceId === u.combatantId && c.abilityId === u.abilityId)
      && !(tick.hides ?? []).some(h => h.combatantId === u.combatantId));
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

    // Effects, one exchange each: stabilizes, each ability's conditions (3B.4), Call Outs (3C PR 3), Hides (3C PR 4), Escapes.
    // Defend's Guarded showed at the start.
    const missedLines: string[] = [];
    const effects = effectExchanges(tick, uses, tracker, missedLines);
    pendingFeed.push(...missedLines);
    for (const ex of effects) pushExchange(beats, t, 'effects', ex, undefined, timing, takeFeed, null);

    // Spotting (3C PR 4) closes the tick: ❗ SPOTTED over whoever was found, visible to the spotter's side from now on.
    for (const sp of tick.spotted ?? []) {
      const ex = exchange(sp.spotterId, [sp.hiddenId], announceSpotted(sp), [sp.feedText]);
      ex.auras.push({ combatantId: sp.hiddenId, kind: 'debuff' });
      ex.floats.push({ combatantId: sp.hiddenId, text: '❗ SPOTTED', kind: 'reaction' });
      ex.cues = { hidden: { [sp.hiddenId]: false } };
      const impact = pushExchange(beats, t, 'spotted', ex, undefined, timing, takeFeed, null);
      if (impact && sp.spotterId) sight?.show(impact, sp.hiddenId);
    }

    // Nothing visible happened this tick (defends, idles): a short beat for it.
    if (beats.length === beatsBefore)
      beats.push({ tick: t, phase: 'idle', durationMs: timing.idleMs, feed: takeFeed() });

    if (tick.stamina?.length) {
      const restores = new Map(restoring.map(u => [u.combatantId, u.staminaRestored ?? 0]));
      addStaminaCues(tick.stamina, played, beats[beats.length - 1], restores, restoreBeat);
    }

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

  // Then conditions' periodic damage and healing, netted per combatant (3B.4 PR 2): one card each.
  const periodic = payload.periodic ?? [];
  if (periodic.length > 0) {
    endOfRound();
    const byCombatant = new Map<string, PeriodicResultDto[]>();
    for (const p of periodic) byCombatant.set(p.combatantId, [...(byCombatant.get(p.combatantId) ?? []), p]);
    for (const [id, entries] of byCombatant) {
      const before = hpNow.get(id);
      const last = entries[entries.length - 1];
      const ex = exchange(null, [id], announcePeriodic(entries, before), entries.map(p => p.feedText));
      for (const p of entries) {
        const kind: AuraKind = p.kind === 'heal' ? 'heal' : 'hurt';
        if (!ex.auras.some(a => a.combatantId === id && a.kind === kind)) ex.auras.push({ combatantId: id, kind });
        ex.floats.push(p.kind === 'heal'
          ? { combatantId: id, text: `+${p.amount}`, kind: 'heal' }
          : { combatantId: id, text: `${periodicIcon(p.tags)}-${p.amount}`, kind: 'periodic' });
      }
      ex.hp.push({ target: id, delta: last.newHp - (before ?? last.newHp), final: last.newHp, finishing: false });
      hpNow.set(id, last.newHp);
      pushExchange(beats, lastTick, 'periodic', ex, { [id]: last.newHp }, timing, takeFeed, null);
    }

    // Anyone it dropped falls now, together, as in a tick: Downed (their bleedout starts next round) or dead.
    const fell: Record<string, StatusView> = {};
    const downFloats: FloatCue[] = [];
    const cleared: Record<string, ActiveConditionDto[]> = {};
    const fallers: { name: string; downed: boolean }[] = [];
    for (const p of periodic.filter(p => p.fell)) {
      if (fell[p.combatantId]) continue;
      const status = toStatus(p.status, true);
      fell[p.combatantId] = { status, bleedoutRoundsLeft: status === 'downed' ? finalBleedout.get(p.combatantId) ?? 0 : 0 };
      if (status === 'downed') downFloats.push({ combatantId: p.combatantId, text: 'DOWN', kind: 'damage' });
      if (tracker.clear(p.combatantId)) cleared[p.combatantId] = [];
      fallers.push({ name: p.combatantName, downed: status === 'downed' });
    }
    if (Object.keys(fell).length > 0) {
      const beat: PlaybackBeat = {
        tick: lastTick, phase: 'defeats', durationMs: timing.defeatMs, statuses: fell, floats: downFloats, announce: announceFalls(fallers),
      };
      if (Object.keys(cleared).length > 0) beat.conditions = cleared;
      beats.push(beat);
    }
  }

  // End of round: bleedout countdowns tick, and anyone at 0 dies (3B.5): one card each.
  for (const b of payload.endOfRound ?? []) {
    endOfRound();
    const ex = exchange(null, [b.combatantId], announceBleedout(b), [b.feedText]);
    ex.cues = { statuses: { [b.combatantId]: b.died ? { status: 'dead', bleedoutRoundsLeft: 0 } : { status: 'downed', bleedoutRoundsLeft: b.roundsLeft } } };
    ex.floats.push(b.died
      ? { combatantId: b.combatantId, text: 'bled out', kind: 'damage' }
      : { combatantId: b.combatantId, text: `bleeding: ${b.roundsLeft}`, kind: 'status' });
    pushExchange(beats, lastTick, 'bleedout', ex, undefined, timing, takeFeed, null);
  }

  // End of round: stamina comes back (stamina rules), on the closing beat.
  const recovered = payload.staminaRecovered ?? [];
  if (recovered.length > 0) {
    endOfRound();
    pendingFeed.push(...recovered.map(r => r.feedText));
  }

  // End of round: conditions that ran out go (3B.4), named on one card; chips end on the server's lists.
  const expired = payload.expiredConditions ?? [];
  if (expired.length > 0) {
    endOfRound();
    pendingFeed.push(...expired.map(x => x.feedText));
    const conditions: Record<string, ActiveConditionDto[]> = {};
    for (const u of payload.updatedCombatants ?? [])
      if (expired.some(x => x.combatantId === u.id)) conditions[u.id] = u.conditions ?? [];
    beats.push({ tick: lastTick, phase: 'expiries', durationMs: timing.expiryMs, conditions, announce: announceExpiries(expired), feed: takeFeed() });
  }

  if (pendingFeed.length > 0)
    beats.push({ tick: lastTick, phase: 'idle', durationMs: timing.idleMs, feed: takeFeed() });

  if (recovered.length > 0) {
    const closing = beats[beats.length - 1];
    closing.stamina = Object.fromEntries(recovered.map(r => [r.combatantId, r.stamina]));
    closing.floats = [...(closing.floats ?? []), ...recovered.map(r => ({ combatantId: r.combatantId, text: `+${r.amount} stamina`, kind: 'stamina' as const }))];
  }

  // Who each beat involves, once every cue is on it, for the camera to follow (SPRINT_3M M4).
  for (const beat of beats) {
    const focus = beatFocus(beat);
    if (focus.length > 0) beat.focus = focus;
  }
  return beats;
}
