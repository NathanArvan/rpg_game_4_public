import { AbilityDto, PlannedActionEntry } from '../../contracts/hub-contracts.generated';
import { BattleGrid, blankGrid, findPath, gridFor, inBounds, isEdge, NO_OBSTACLES, PathObstacles, pathCost, stepCost, TerrainInfo } from '../../rules/pathfinder';
import { LeyField, leyAt } from '../../rules/ley-field';
import { inMeleeReach } from '../../rules/elevation';
import { Position } from '../map/map.state.model';

/**
 * Action-point helpers for planning a queue of actions (roadmap 3B.2). They mirror the server's
 * PlanValidator so the UI only offers plans the server will accept:
 *  - the queue's total AP cost must fit the combatant's maxAp;
 *  - all of a round's moves share the combatant's movementRange movement points, each move costing its
 *    path around walls (3M.2, rules/pathfinder.ts; a step costs the terrain it enters, 3M PR 5) from where
 *    the previous queued move ends; a cell that blocks movement or is walled off can't be reached;
 *  - an ability (3B.3) costs its own AP, can't be queued while on cooldown, and one with a
 *    cooldown can be queued at most once per round;
 *  - an ability that moves (Dash, Charge) moves the planner too: a move to a cell within its
 *    maxCells movement points of where the earlier moves end, a move to a target estimated toward it;
 *    the points of a move that uses the movement budget count toward it;
 *  - a Disengage (3B.6) is a move in every way (budget, route, Rooted) that costs 2 AP and provokes
 *    no opportunity attacks;
 *  - a prepared reaction (3B.6 PR 2: Brace, Overwatch) takes no target and must be the last action
 *    in the queue: nothing can follow it;
 *  - an ability that requires Channeling (3M.5: Ley Burst) needs the moves queued before it to end on a
 *    ley cell (the budgets already include Channeling: the server sends the effective values);
 *  - a Call Out (3C PR 3) costs 1 AP and takes no target, and is allowed only when the server lists `call_out` in the
 *    round's AP costs (a "callout" encounter);
 *  - an Escape (H2.2) costs 1 AP, takes no target, must be the last action, and the moves queued before it must end on
 *    the map's edge (Rooted doesn't stop it).
 */

/** A queue entry with every optional field empty, so callers only give what their action uses. */
export function entry(type: string, fields: Partial<Omit<PlannedActionEntry, 'type'>> = {}): PlannedActionEntry {
  return { type, targetCell: null, targetCombatantId: null, abilityId: null, targetCombatantIds: null, ...fields };
}

/** AP per action type, used until the server's PlanningPhaseStarted delivers its own table. */
export const DEFAULT_AP_COSTS: Readonly<Record<string, number>> = {
  move: 1,
  melee_attack: 2,
  ranged_attack: 2,
  defend: 1,
  stabilize: 2,
  disengage: 2,
  escape: 1,
};

/** A plain move or a Disengage (3B.6): both walk to a target cell and share the movement budget. */
export function isMoveType(type: string): boolean {
  return type === 'move' || type === 'disengage';
}

/** AP budget for a combatant whose server DTO doesn't carry one. */
export const DEFAULT_MAX_AP = 4;

/**
 * One combatant's AP cost table (H2.1, SPRINT_H2_1 T6): its own costs (a trait hook, e.g. Field Medic's 1-AP Stabilize)
 * over the phase's, as the server's `RulesConfig.ApCost` reads them.
 */
export function costsFor(
  combatant: { apCosts?: Readonly<Record<string, number>> | null } | null | undefined,
  phaseCosts: Readonly<Record<string, number>>,
): Readonly<Record<string, number>> {
  const own = combatant?.apCosts;
  return own && Object.keys(own).length ? { ...phaseCosts, ...own } : phaseCosts;
}

export function apCost(type: string, costs: Readonly<Record<string, number>>): number {
  return costs[type] ?? DEFAULT_AP_COSTS[type] ?? 0;
}

/** AP one queued entry costs: basic actions from the cost table, abilities from their definition. */
export function entryCost(
  action: PlannedActionEntry, costs: Readonly<Record<string, number>>, abilities: readonly AbilityDto[] = [],
): number {
  if (action.type === 'ability') return abilities.find(a => a.id === action.abilityId)?.apCost ?? 0;
  return apCost(action.type, costs);
}

export function apSpent(
  queue: readonly PlannedActionEntry[], costs: Readonly<Record<string, number>>, abilities: readonly AbilityDto[] = [],
): number {
  return queue.reduce((sum, a) => sum + entryCost(a, costs, abilities), 0);
}

/** Whether appending a basic action of this type keeps the queue within the AP budget. */
export function canAfford(
  queue: readonly PlannedActionEntry[], type: string, maxAp: number, costs: Readonly<Record<string, number>>,
  abilities: readonly AbilityDto[] = [],
): boolean {
  return apSpent(queue, costs, abilities) + apCost(type, costs) <= maxAp;
}

/** Whether appending this entry keeps the queue within the AP budget. */
export function canAffordEntry(
  queue: readonly PlannedActionEntry[], action: PlannedActionEntry, maxAp: number,
  costs: Readonly<Record<string, number>>, abilities: readonly AbilityDto[] = [],
): boolean {
  return apSpent(queue, costs, abilities) + entryCost(action, costs, abilities) <= maxAp;
}

/**
 * Whether the ability is blocked by its cooldown: still cooling down (`left` rounds), or already
 * queued this round (an ability with a cooldown is once per round). Null if neither.
 */
export function cooldownBlock(
  ability: AbilityDto, queue: readonly PlannedActionEntry[], cooldowns: Readonly<Record<string, number>>,
): { reason: 'cooldown'; left: number } | { reason: 'once_per_round' } | null {
  const left = cooldowns[ability.id] ?? 0;
  if (left > 0) return { reason: 'cooldown', left };
  if (ability.cooldown > 0 && queue.some(a => a.type === 'ability' && a.abilityId === ability.id)) return { reason: 'once_per_round' };
  return null;
}

/** What a combatant's conditions stop it doing this round (3B.4 PR 3): sent by the server, never recomputed. */
export interface PlanBlock {
  /** 'all' (can't act: skips the round) or 'move' (can't move). */
  kind: string;
  conditionName: string;
}

/** The condition that stops the combatant doing `kind` this round, or undefined. */
export function blockOf(blocks: readonly PlanBlock[] | null | undefined, kind: 'all' | 'move'): PlanBlock | undefined {
  return blocks?.find(b => b.kind === kind);
}

/**
 * Why the combatant skips this round (SPRINT_3B4 C8), in the server's words, or null if it can act: a
 * condition stops every action (Stunned), or it has no AP. The server locks such a combatant in by itself.
 */
export function skipsRoundReason(c: { characterName: string; maxAp: number; blocks?: readonly PlanBlock[] | null }): string | null {
  const stun = blockOf(c.blocks, 'all');
  if (stun) return `${c.characterName} is ${stun.conditionName} and can't act this round.`;
  if (c.maxAp <= 0) return `${c.characterName} has no AP this round and can't act.`;
  return null;
}

/** Whether the entry would move its user: a move, or an ability with a move effect (Dash, Charge). */
export function entryMoves(action: PlannedActionEntry, abilities: readonly AbilityDto[]): boolean {
  return isMoveType(action.type) || (action.type === 'ability' && !!abilities.find(a => a.id === action.abilityId)?.move);
}

/**
 * Why the ability can't be added to the queue right now, or null if it can (3B.3; mirrors the
 * server's PlanValidator): it moves while a condition stops moving (Rooted, 3B.4), on cooldown,
 * already queued (abilities with a cooldown are once per round), or not enough AP left. Short text
 * for the ability bar.
 */
export function abilityUnavailableReason(
  ability: AbilityDto, queue: readonly PlannedActionEntry[], maxAp: number,
  costs: Readonly<Record<string, number>>, abilities: readonly AbilityDto[], cooldowns: Readonly<Record<string, number>>,
  blocks: readonly PlanBlock[] = [],
  onLeyPoint?: boolean,
): string | null {
  if (queuedPrepared(queue, abilities)) return 'A prepared reaction ends the queue';
  if (queuedEscape(queue)) return 'Escape ends the queue';
  // 3M.5: an ability that requires Channeling needs the queue so far to end on a ley cell (onLeyPoint: undefined = unknown).
  if (ability.requiresChanneling && onLeyPoint === false) return 'Needs you on a ley point';
  const root = blockOf(blocks, 'move');
  if (root && ability.move) return `${root.conditionName}: can't move`;
  const block = cooldownBlock(ability, queue, cooldowns);
  if (block?.reason === 'cooldown') return `On cooldown for ${block.left} more ${block.left === 1 ? 'round' : 'rounds'}`;
  if (block?.reason === 'once_per_round') return 'Already queued this round';
  if (apSpent(queue, costs, abilities) + ability.apCost > maxAp) return 'Not enough AP left';
  return null;
}

/** A prepared reaction (3B.6): it ends its queue and watches for its trigger for the rest of the round. */
export function isPrepared(ability: AbilityDto | undefined | null): boolean {
  return ability?.activation === 'prepared';
}

/** The server's message for an ability that requires Channeling, planned off a ley cell (SPRINT_3M M18 (e)). */
export function needsLeyPointError(abilityName: string): string {
  return `${abilityName} needs its user on a ley point`;
}

/** The server's message when anything follows a prepared reaction (SPRINT_3B6 X7). */
export const PREPARED_NOT_LAST = 'A prepared reaction must be the last action in the queue.';

/** The prepared reaction that ends the queue (nothing more can be queued after it), or undefined. */
export function queuedPrepared(queue: readonly PlannedActionEntry[], abilities: readonly AbilityDto[]): AbilityDto | undefined {
  const last = queue[queue.length - 1];
  if (last?.type !== 'ability') return undefined;
  const ability = abilities.find(a => a.id === last.abilityId);
  return isPrepared(ability) ? ability : undefined;
}

/** The server's message when anything follows an Escape (SPRINT_H2_2 E3). */
export const ESCAPE_NOT_LAST = 'Escape must be the last action in the queue.';

/** The server's message for an Escape where the moves before it don't end on the map's edge. */
export function escapeNeedsEdgeError(cell: Position): string {
  return `Escape needs an edge cell: (${cell.x}, ${cell.y}) isn't one.`;
}

/** The queue ends with an Escape (SPRINT_H2_2 E3). */
export function queuedEscape(queue: readonly PlannedActionEntry[]): boolean {
  return queue[queue.length - 1]?.type === 'escape';
}

/** Nothing more can be queued: the queue ends with a prepared reaction or an Escape. */
export function queueEnded(queue: readonly PlannedActionEntry[], abilities: readonly AbilityDto[]): boolean {
  return !!queuedPrepared(queue, abilities) || queuedEscape(queue);
}

/** The ability is aimed at a cell the player picks: it moves its user there (Dash). */
export function abilityTakesCell(ability: AbilityDto): boolean {
  return ability.move?.to === 'cell';
}

/** The ability's targets are picked by the player ("combatant", "combatants"), not found when it resolves. */
export function abilityTakesTargets(ability: AbilityDto): boolean {
  return ability.targeting.kind === 'combatant' || ability.targeting.kind === 'combatants';
}

/** Most targets the player picks for the ability: 1, or its count for "combatants"; 0 if none are picked. */
export function maxTargets(ability: AbilityDto): number {
  if (ability.targeting.kind === 'combatants') return ability.targeting.count ?? 1;
  return ability.targeting.kind === 'combatant' ? 1 : 0;
}

/**
 * Why an ability entry has the wrong target shape for its targeting kind, or null (3B.3; mirrors
 * the server's PlanValidator): one target for "combatant", 1..count distinct ones for
 * "combatants", none for "auto", "self" and "trigger" (prepared reactions, 3B.6).
 */
export function targetShapeError(ability: AbilityDto, action: PlannedActionEntry): string | null {
  const hasOne = !!action.targetCombatantId;
  const listed = action.targetCombatantIds?.length ?? 0;
  const count = ability.targeting.count ?? 1;
  // A missing cell (Dash) isn't a target-shape error: like the server, validatePlan reports it with the move, after AP.
  if (action.targetCell && !abilityTakesCell(ability)) return `${ability.name} doesn't take a target cell.`;
  switch (ability.targeting.kind) {
    case 'combatant':
      return !hasOne || listed > 0 ? `${ability.name} needs one target.` : null;
    case 'self':
    case 'auto':
    case 'trigger':
      return hasOne || listed > 0 ? `${ability.name} doesn't take a target.` : null;
    case 'combatants':
      if (hasOne || listed === 0) return `${ability.name} needs between 1 and ${count} targets.`;
      if (listed > count) return `${ability.name} can target at most ${count}.`;
      if (new Set(action.targetCombatantIds).size !== listed) return `${ability.name} can't target the same combatant twice.`;
      return null;
    default:
      return `${ability.name} targets a cell, which isn't supported yet.`;
  }
}

export function chebyshev(a: Position, b: Position): number {
  return Math.max(Math.abs(a.x - b.x), Math.abs(a.y - b.y));
}

/** Melee reach (the server's RulesConfig.MeleeReach): how close a move to a target gets. */
export const MELEE_REACH = 1;

/**
 * Movement points from `from` to `to` along the map's cheapest path (3M.2, SPRINT_3M M10, M20), ignoring everyone else;
 * null when the map gives no path. Without a map, the open-grid (Chebyshev) distance.
 */
export function moveCost(grid: BattleGrid | undefined, from: Position, to: Position): number | null {
  return grid ? pathCost(grid, from, to) : chebyshev(from, to);
}

/** The server's message for a wall or walled-off target (SPRINT_3M M10). */
export function cantReachError(cell: Position): string {
  return `Can't reach (${cell.x}, ${cell.y}) from here.`;
}

/** The server's message for a move that costs more movement than is left this round (SPRINT_3M M20). */
export function overBudgetError(cell: Position, cost: number, left: number): string {
  return `(${cell.x}, ${cell.y}) costs ${cost} movement; you have ${Math.max(0, left)} left.`;
}

/** The server's message for an ability move (Dash) whose path costs more than its maxCells points (SPRINT_3M M20). */
export function abilityOverBudgetError(abilityName: string, max: number, cell: Position, cost: number): string {
  return `${abilityName} moves at most ${max} movement; (${cell.x}, ${cell.y}) costs ${cost}.`;
}

/**
 * Where a move to a target (Charge) is expected to end, the movement points it uses (`cells`) and the path it walks:
 * along the map's path toward the target's current position until within melee reach, stopping before a step that
 * `cap` points can't pay for (mirrors the server's PlanValidator estimate; the real cell is picked when the round
 * resolves). With `obstacles`, the path goes around them and pays for bodies (the planning preview).
 */
export function estimateMoveToTarget(
  from: Position, target: Position, cap: number, grid?: BattleGrid, obstacles: PathObstacles = NO_OBSTACLES,
): { end: Position; cells: number; path: Position[] } {
  const map = grid ?? blankGrid(Math.max(from.x, target.x) + 1, Math.max(from.y, target.y) + 1);
  const routed: PathObstacles = { ...obstacles, blocked: withoutKey(obstacles.blocked, target) };
  const full = findPath(map, from, target, routed) ?? [from];
  const toReach = full.findIndex(c => inMeleeReach(map, c, target, MELEE_REACH)); // heights count (3M PR 6)
  const last = toReach < 0 ? 0 : toReach;
  let at = 0, spent = 0;
  while (at < last) {
    const step = stepCost(map, full[at], full[at + 1], routed);
    if (spent + step > cap) break;
    spent += step;
    at++;
  }
  return { end: full[at], cells: spent, path: full.slice(0, at + 1) };
}

function withoutKey(keys: ReadonlySet<string>, p: Position): ReadonlySet<string> {
  const key = `${p.x},${p.y}`;
  if (!keys.has(key)) return keys;
  const copy = new Set(keys);
  copy.delete(key);
  return copy;
}

/**
 * Walks a queue the way the server's PlanValidator does: where each move (plain or by an ability)
 * leaves the planner, and how many of the round's movement points they use (`cells`), measured along the map's paths
 * (3M.2, 3M PR 5). Ability moves off the budget (Dash) move the planner without using points; a move to a target is
 * estimated from the target's current position (`positions`), capped at its maxCells and the budget left.
 */
export function walkQueue(
  start: Position | undefined, queue: readonly PlannedActionEntry[], abilities: readonly AbilityDto[] = [],
  movementRange = Infinity, positions: Readonly<Record<string, Position>> = {}, grid?: BattleGrid,
): { position: Position | undefined; cells: number } {
  let pos = start;
  let cells = 0;
  for (const a of queue) {
    if (isMoveType(a.type) && a.targetCell) {
      if (pos) cells += moveCost(grid, pos, a.targetCell) ?? chebyshev(pos, a.targetCell);
      pos = a.targetCell;
      continue;
    }
    const move = a.type === 'ability' ? abilities.find(x => x.id === a.abilityId)?.move : undefined;
    if (!move || !pos) continue;
    if (move.to === 'cell') {
      if (!a.targetCell) continue;
      if (move.usesMovementBudget) cells += moveCost(grid, pos, a.targetCell) ?? chebyshev(pos, a.targetCell);
      pos = a.targetCell;
    } else {
      const target = a.targetCombatantId ? positions[a.targetCombatantId] : undefined;
      if (!target) continue;
      const cap = move.usesMovementBudget ? Math.min(move.maxCells, Math.max(0, movementRange - cells)) : move.maxCells;
      const estimate = estimateMoveToTarget(pos, target, cap, grid);
      if (move.usesMovementBudget) cells += estimate.cells;
      pos = estimate.end;
    }
  }
  return { position: pos, cells };
}

/** Where the combatant would stand after its queued moves (ignoring anyone who might block it). */
export function projectedPosition(
  start: Position | undefined, queue: readonly PlannedActionEntry[], abilities: readonly AbilityDto[] = [],
  movementRange = Infinity, positions: Readonly<Record<string, Position>> = {}, grid?: BattleGrid,
): Position | undefined {
  return walkQueue(start, queue, abilities, movementRange, positions, grid).position;
}

/** Movement points of the round's budget the queued moves use, each measured from where the previous one ends. */
export function moveCellsUsed(
  start: Position | undefined, queue: readonly PlannedActionEntry[], abilities: readonly AbilityDto[] = [],
  movementRange = Infinity, positions: Readonly<Record<string, Position>> = {}, grid?: BattleGrid,
): number {
  return walkQueue(start, queue, abilities, movementRange, positions, grid).cells;
}

/**
 * Why a move-to-cell ability (Dash) can't go to `cell` from where the queue's moves end, or null
 * (mirrors the server's PlanValidator): on the map, reachable, its path costing at most its maxCells movement points,
 * and within the budget left if it uses the movement budget.
 */
export function abilityCellError(
  ability: AbilityDto, from: Position, cell: Position, cellsUsed: number, movementRange: number, grid: BattleGrid,
): string | null {
  const move = ability.move;
  if (!move || move.to !== 'cell') return `${ability.name} doesn't take a target cell.`;
  if (!inBounds(grid, cell)) return outOfBoundsError(grid.width, grid.height);
  const steps = pathCost(grid, from, cell);
  if (steps === null) return cantReachError(cell);
  if (steps > move.maxCells) return abilityOverBudgetError(ability.name, move.maxCells, cell, steps);
  if (move.usesMovementBudget && cellsUsed + steps > movementRange)
    return overBudgetError(cell, steps, movementRange - cellsUsed);
  return null;
}

/** An enemy that could strike a mover stepping out of its reach (3B.6): only its position at planning time is known. */
export interface Threat {
  id: string;
  name: string;
  position: Position;
}

/**
 * The enemies whose melee reach `path` steps out of (SPRINT_3B6 X2), each once, in the order given: the
 * opportunity attacks a plain move along it would provoke if nobody else moved. A forecast from planning
 * positions only (enemies may move, and an enemy that moves in the same tick doesn't react).
 */
export function provokedBy(path: readonly Position[], threats: readonly Threat[], grid?: BattleGrid, reach = MELEE_REACH): Threat[] {
  // Melee reach counts heights (3M PR 6): not across a cliff.
  const inReach = (a: Position, b: Position) => grid ? inMeleeReach(grid, a, b, reach) : chebyshev(a, b) <= reach;
  return threats.filter(t => path.some((cell, i) => i > 0 && inReach(t.position, path[i - 1]) && !inReach(t.position, cell)));
}

/** What {@link validatePlan} needs to know about the planner and the board. */
export interface PlanFacts {
  maxAp: number;
  movementRange: number;
  abilities: readonly AbilityDto[];
  /** Abilities on cooldown at the start of planning: id → rounds left. */
  cooldowns: Readonly<Record<string, number>>;
  /** Where the planner stands at the start of planning; undefined if unknown. */
  start: Position | undefined;
  /** Everyone's position at the start of planning, to estimate moves to a target (Charge). */
  positions?: Readonly<Record<string, Position>>;
  gridWidth: number;
  gridHeight: number;
  /** The map's terrain rows (3M.2); empty or absent: a blank gridWidth × gridHeight map. */
  terrain?: readonly string[];
  /** The server's terrain table (3M PR 5): what each code costs and blocks; absent: floor and wall only. */
  terrainTypes?: readonly TerrainInfo[];
  /** Height of each cell by row (3M PR 6); absent or null: flat. */
  heights?: readonly (readonly number[])[] | null;
  /** AP per basic action type; defaults to {@link DEFAULT_AP_COSTS}. */
  costs?: Readonly<Record<string, number>>;
  /** What the planner's conditions stop it doing this round (3B.4 PR 3). maxAp / movementRange are already the effective values. */
  blocks?: readonly PlanBlock[];
  /** The map's compiled ley points (3M.5): an ability that requires Channeling needs the moves before it to end on one. */
  ley?: LeyField;
}

/** Result of {@link validatePlan}: the server's PlanCheck. */
export interface PlanCheck {
  /** Null when the queue is legal; otherwise the first rule it breaks, in the server's words. */
  error: string | null;
  /** AP the queue costs (up to the failing entry when invalid). */
  ap: number;
  /** Movement points the queue's moves use (up to the failing entry when invalid). */
  cells: number;
}

/**
 * The whole-queue check the server's PlanValidator makes, entry by entry in the same order (ability
 * loadout, cooldown, once per round and target shape → AP budget → moves), built from the helpers
 * above. Run against the cases in contracts/plan-validation-cases.json together with the server, so
 * the two can't drift apart unnoticed.
 */
export function validatePlan(queue: readonly PlannedActionEntry[], facts: PlanFacts): PlanCheck {
  const costs = facts.costs ?? DEFAULT_AP_COSTS;
  const positions = facts.positions ?? {};
  const { movementRange } = facts;
  const grid = gridFor(facts.terrain, facts.gridWidth, facts.gridHeight, facts.terrainTypes, facts.heights);
  const stun = blockOf(facts.blocks, 'all');
  if (queue.length > 0 && stun) return { error: `This combatant is ${stun.conditionName} and can't act this round.`, ap: 0, cells: 0 };
  const root = blockOf(facts.blocks, 'move');
  let ap = 0;
  for (let i = 0; i < queue.length; i++) {
    const action = queue[i];
    const before = queue.slice(0, i);
    const walked = walkQueue(facts.start, before, facts.abilities, movementRange, positions, grid);
    const fail = (error: string): PlanCheck => ({ error, ap, cells: walked.cells });
    if (queuedPrepared(before, facts.abilities)) return fail(PREPARED_NOT_LAST);
    if (action.type === 'call_out' && !callOutAllowed(costs)) return fail(CALL_OUT_NOT_ALLOWED);
    if (queuedEscape(before)) return fail(ESCAPE_NOT_LAST);
    if (action.type === 'escape') {
      if (!walked.position) return fail('Current position not found.');
      if (!isEdge(grid, walked.position)) return fail(escapeNeedsEdgeError(walked.position));
    }
    if (action.type === 'defend' && costs['defend'] === undefined) return fail(DEFEND_NOT_USED);

    const ability = action.type === 'ability' ? facts.abilities.find(a => a.id === action.abilityId) : undefined;
    if (action.type === 'ability') {
      if (!ability) return fail(`This combatant doesn't have the ability '${action.abilityId}'.`);
      const block = cooldownBlock(ability, before, facts.cooldowns);
      if (block?.reason === 'cooldown')
        return fail(`${ability.name} is on cooldown for ${block.left} more ${block.left === 1 ? 'round' : 'rounds'}.`);
      if (block?.reason === 'once_per_round') return fail(`${ability.name} can only be used once per round.`);
      const shape = targetShapeError(ability, action);
      if (shape) return fail(shape);
      // SPRINT_3M M18 (e): where the moves queued before it end must be a ley cell.
      if (ability.requiresChanneling && !leyAt(facts.ley, walked.position)) return fail(needsLeyPointError(ability.name));
    }

    if (root && (isMoveType(action.type) || ability?.move)) return fail(`This combatant is ${root.conditionName} and can't move.`);

    ap += entryCost(action, costs, facts.abilities);
    if (ap > facts.maxAp)
      return fail(`Not enough AP: this plan costs ${apSpent(queue, costs, facts.abilities)} AP but only ${facts.maxAp} AP are available.`);

    if (ability?.move) {
      if (!walked.position) return fail('Current position not found.');
      if (ability.move.to === 'cell') {
        if (!action.targetCell) return fail(`${ability.name} needs a target cell.`);
        const cellError = abilityCellError(ability, walked.position, action.targetCell, walked.cells, movementRange, grid);
        if (cellError) return fail(cellError);
      }
      continue;
    }

    if (!isMoveType(action.type)) continue;
    if (!action.targetCell) return fail('Move action requires a target cell.');
    if (!inBounds(grid, action.targetCell)) return fail(outOfBoundsError(grid.width, grid.height));
    if (!walked.position) return fail('Current position not found.');
    const cost = pathCost(grid, walked.position, action.targetCell);
    if (cost === null) return fail(cantReachError(action.targetCell));
    if (walked.cells + cost > movementRange)
      return { error: overBudgetError(action.targetCell, cost, movementRange - walked.cells), ap, cells: walked.cells + cost };
  }
  return { error: null, ap, cells: walkQueue(facts.start, queue, facts.abilities, movementRange, positions, grid).cells };
}

/** The server's message for a Call Out in an encounter that doesn't use them (3C PR 3, PlanValidator.CallOutNotAllowed). */
export const CALL_OUT_NOT_ALLOWED = "Call Out isn't used in this encounter.";

/** The server's message for a Defend with the stamina rules, whose AP costs don't list it (PlanValidator.DefendNotUsed). */
export const DEFEND_NOT_USED = "Defend isn't used with stamina rules.";

/** Allies Call Out in this encounter (3C PR 3): the server lists `call_out` among the round's AP costs only then. */
export function callOutAllowed(costs: Readonly<Record<string, number>>): boolean {
  return costs['call_out'] !== undefined;
}

/** The server's message for a cell off the grid. */
function outOfBoundsError(gridWidth: number, gridHeight: number): string {
  return `Target cell is out of bounds (0–${gridWidth - 1}, 0–${gridHeight - 1}).`;
}

/** Text for one queued action, e.g. "Move to (3, 4)", "Melee Attack on Goblin" or "Power Strike on Goblin". */
export function describeAction(
  action: PlannedActionEntry, nameOf: (id: string) => string | undefined,
  abilityNameOf: (id: string) => string | undefined = () => undefined,
): string {
  if (action.type === 'move' && action.targetCell)
    return `Move to (${action.targetCell.x}, ${action.targetCell.y})`;
  if (action.type === 'disengage' && action.targetCell)
    return `Disengage to (${action.targetCell.x}, ${action.targetCell.y})`;
  const target = action.targetCombatantId ? nameOf(action.targetCombatantId) : undefined;
  if (action.type === 'melee_attack') return target ? `Melee Attack on ${target}` : 'Melee Attack';
  if (action.type === 'ranged_attack') return target ? `Ranged Attack on ${target}` : 'Ranged Attack';
  if (action.type === 'defend') return 'Defend';
  if (action.type === 'call_out') return 'Call Out';
  if (action.type === 'escape') return 'Escape';
  if (action.type === 'stabilize') return target ? `Stabilize ${target}` : 'Stabilize';
  if (action.type === 'ability') {
    const name = (action.abilityId && abilityNameOf(action.abilityId)) || action.abilityId || 'Ability';
    if (action.targetCell) return `${name} to (${action.targetCell.x}, ${action.targetCell.y})`;
    const targets = action.targetCombatantIds?.length
      ? action.targetCombatantIds.map(id => nameOf(id) ?? '?').join(', ')
      : target;
    return targets ? `${name} on ${targets}` : name;
  }
  return action.type;
}

/** A whole queue as "1. Move to (3, 4) → 2. Melee Attack on Goblin" (no number for a single action). */
export function describeQueue(
  queue: readonly PlannedActionEntry[], nameOf: (id: string) => string | undefined,
  abilityNameOf: (id: string) => string | undefined = () => undefined,
): string {
  if (queue.length === 1) return describeAction(queue[0], nameOf, abilityNameOf);
  return queue.map((a, i) => `${i + 1}. ${describeAction(a, nameOf, abilityNameOf)}`).join(' → ');
}

/** The bits of a combatant that decide whether an ability can target it. */
interface TargetFacts {
  id: string;
  combatantType: string;
  status: string;
}

/**
 * Whether the caster may plan this ability on the target (3B.3; mirrors the server's planning
 * check): the target's side fits the ability's filter (sides by combatant type), it isn't dead,
 * and a "downed_ally" ability needs a downed target. Range is checked when the round resolves,
 * since either of them may move first.
 */
export function canTargetWithAbility(caster: TargetFacts, target: TargetFacts, ability: AbilityDto): boolean {
  const isSelf = caster.id === target.id;
  const sameSide = caster.combatantType === target.combatantType;
  const t = ability.targeting;
  const sideOk = t.filter === 'enemy' ? !sameSide
    : t.filter === 'ally' || t.filter === 'downed_ally' ? sameSide && (!isSelf || t.includeSelf)
    : !isSelf || t.includeSelf;
  if (!sideOk || target.status === 'dead') return false;
  return t.filter !== 'downed_ally' || target.status === 'downed';
}
