import { AbilityDto, PlannedActionEntry } from '../../../contracts/hub-contracts.generated';
import { Combatant } from '../../../state/encounter/encounter.model';
import {
  abilityCellError, abilityTakesCell, abilityTakesTargets, blockOf, canAfford, canTargetWithAbility, chebyshev,
  estimateMoveToTarget, isMoveType, MELEE_REACH, provokedBy, queueEnded, skipsRoundReason, walkQueue,
  costsFor,
} from '../../../state/encounter/plan-queue';
import { Position } from '../../../state/map/map.state.model';
import { BattleGrid, gridFor, hasHeights, hasSightBlockers, isEdge, isPassable, PathObstacles, pathToward, reachable, TerrainInfo } from '../../../rules/pathfinder';
import { lineOfSightClear } from '../../../rules/line-of-sight';
import { acrossCliff, heightAccuracy, inMeleeReach } from '../../../rules/elevation';

/**
 * Every highlight the grid shows on its cells, worked out once whenever what they depend on changes (SPRINT_3M M2),
 * instead of each cell calling half a dozen methods on every change detection. Pure: the grid builds the input from
 * its state and binds one `[class]` (and `title`) per cell from the result.
 */

/** The key cells are looked up by: "x,y". */
export function cellKey(x: number, y: number): string {
  return `${x},${y}`;
}

export interface HighlightInput {
  width: number;
  height: number;
  /** The map's terrain rows (3M.2); empty for a blank map. Walls take no highlights. */
  terrain?: readonly string[];
  /** The server's terrain table (3M PR 5): what each code costs and blocks. */
  terrainTypes?: readonly TerrainInfo[];
  /** Height of each cell by row (3M PR 6); null or absent for a flat map. */
  heights?: readonly (readonly number[])[] | null;
  /** In combatant order: the first one on a cell is the one there (as the grid's tokenAt finds it). */
  combatants: readonly Combatant[];
  /** Planning positions: where moves are measured from and threats stand. */
  positions: Readonly<Record<string, Position>>;
  /** Positions on screen (the playback's while a round plays back): who occupies a cell. */
  shownPositions: Readonly<Record<string, Position>>;
  apCosts: Readonly<Record<string, number>>;
  /**
   * Whose move range to show (the GM's monster, or the character being planned for while not locked in), its queue,
   * and the kind of move the next click queues; null to show none.
   */
  mover: { combatant: Combatant; queue: readonly PlannedActionEntry[]; moveType: 'move' | 'disengage' } | null;
  /** Hatch move cells that would provoke opportunity attacks (3B.6); off while Disengage is armed. */
  showThreats: boolean;
  /** The armed ability (3B.3), its user and the user's queue; null when none is armed. */
  armed: { ability: AbilityDto; user: Combatant; queue: readonly PlannedActionEntry[] } | null;
  /** The token under the pointer, for the Charge path preview. */
  hoveredId: string | null;
  /** The cell under the pointer, for the move path preview (3M.2). */
  hoveredCell?: Position | null;
  /** This user's queues (blue ghost cells) and the GM's monster queues (red ghost cells). */
  myPlans: Readonly<Record<string, readonly PlannedActionEntry[]>>;
  enemyPlans: Readonly<Record<string, readonly PlannedActionEntry[]>>;
  /** The selected character's queue: its move cells get their step number. */
  selectedPlan: readonly PlannedActionEntry[];
}

export interface GridHighlights {
  /** Free cells the mover can still walk to this round. */
  inRange: Set<string>;
  /** Cells within the armed ability's range (not for a move to a cell). */
  abilityRange: Set<string>;
  /** Cells the armed move-to-cell ability (Dash) can go to. */
  abilityMove: Set<string>;
  /** The expected run of the armed Charge to the hovered target. */
  chargePath: Set<string>;
  /** Move cells that provoke opportunity attacks, with the tooltip naming who from. */
  threatened: Map<string, string>;
  /**
   * The path a move to the hovered cell would walk (3M.2, SPRINT_3M M8), from where the queued moves end, origin
   * included; empty when the hovered cell isn't in range. `forecast` when the move isn't the queue's first action (it
   * resolves in a later tick, when others may have moved).
   */
  movePath: Position[];
  movePathForecast: boolean;
  ghost: Set<string>;
  enemyGhost: Set<string>;
  /** Queue step (1-based) of the selected character's move to a free cell, when it has more than one action. */
  ghostSteps: Partial<Record<string, number>>;
  /** The cell's classes, space-separated; cells with none are left out. */
  classes: Partial<Record<string, string>>;
  /** The cell's tooltip; cells with none are left out. */
  titles: Partial<Record<string, string>>;
  /**
   * Targets out of sight (3M PR 3, SPRINT_3M M14) from where the planner's queued moves end, by combatant id, with the
   * tooltip ("No line of sight from (x, y)"). Shown greyed; clicking one still queues the attack (the target may move).
   */
  outOfSight: Map<string, string>;
  /**
   * Targets the planner would attack from higher ground (3M PR 6, SPRINT_3M M21 #6) from where its queued moves end, by
   * combatant id, with the tooltip ("▲ High ground from (x, y): +2 to hit"). Shown with a ▲ badge.
   */
  highGround: Map<string, string>;
  /**
   * Targets next to where the planner's queued moves end but across a cliff (3M PR 6, M21 #7), by id, with the tooltip:
   * no melee reaches them. With a melee ability armed they're greyed ({@link acrossCliffGreyed}); with none, a click
   * queues a ranged attack instead.
   */
  acrossCliff: Map<string, string>;
  acrossCliffGreyed: boolean;
}

export const NO_HIGHLIGHTS: GridHighlights = {
  inRange: new Set(), abilityRange: new Set(), abilityMove: new Set(), chargePath: new Set(), threatened: new Map(),
  movePath: [], movePathForecast: false,
  ghost: new Set(), enemyGhost: new Set(), ghostSteps: {}, classes: {}, titles: {}, outOfSight: new Map(),
  highGround: new Map(), acrossCliff: new Map(), acrossCliffGreyed: false,
};

/** "▲ High ground from (3, 4): +2 to hit": a target's tooltip when the planner would attack it from above (3M PR 6). */
export function highGroundText(from: Position, bonus: number): string {
  return `▲ High ground from (${from.x}, ${from.y}): +${bonus} to hit`;
}

/** A melee target's tooltip across a cliff (3M PR 6). */
export const CLIFF_TEXT = "Can't reach across a cliff";

/**
 * What heights mean for the targets the planner might click from `from` (3M PR 6): the ones it would hit from higher
 * ground (+2), and the ones next to it across a cliff (no melee). The same candidates as {@link outOfSightFrom}; nothing
 * on a flat map.
 */
export function heightNotesFrom(
  grid: BattleGrid, from: Position, planner: Combatant, combatants: readonly Combatant[],
  positions: Readonly<Record<string, Position>>, ability: AbilityDto | null,
): { highGround: Map<string, string>; acrossCliff: Map<string, string> } {
  const highGround = new Map<string, string>();
  const cliff = new Map<string, string>();
  if (!hasHeights(grid)) return { highGround, acrossCliff: cliff };
  const melee = !ability || ability.tags.includes('melee');
  for (const c of combatants) {
    const at = positions[c.id];
    if (!at || c.id === planner.id) continue;
    const candidate = ability
      ? canTargetWithAbility(planner, c, ability)
      : c.combatantType !== planner.combatantType && c.status !== 'dead';
    if (!candidate) continue;
    const bonus = heightAccuracy(grid, from, at);
    if (bonus > 0 && c.combatantType !== planner.combatantType) highGround.set(c.id, highGroundText(from, bonus));
    if (melee && acrossCliff(grid, from, at, MELEE_REACH))
      cliff.set(c.id, ability ? CLIFF_TEXT : `${CLIFF_TEXT}: a click shoots instead`);
  }
  return { highGround, acrossCliff: cliff };
}

/** "No line of sight from (3, 4)": a hidden target's tooltip and the action bar's warning. */
export function noSightText(from: Position): string {
  return `No line of sight from (${from.x}, ${from.y})`;
}

/**
 * Who the planner can't see from `from` (3M PR 3, SPRINT_3M M14), among the targets it might click: with an ability
 * armed, the ones it may be planned on (side and status); otherwise everyone not on its side and not dead (a click is
 * an attack). Planning positions; nothing on a map without walls.
 */
export function outOfSightFrom(
  grid: BattleGrid, from: Position, planner: Combatant, combatants: readonly Combatant[],
  positions: Readonly<Record<string, Position>>, ability: AbilityDto | null,
): Map<string, string> {
  const hidden = new Map<string, string>();
  if (!hasSightBlockers(grid)) return hidden;
  for (const c of combatants) {
    const at = positions[c.id];
    if (!at || c.id === planner.id) continue;
    const candidate = ability
      ? canTargetWithAbility(planner, c, ability)
      : c.combatantType !== planner.combatantType && c.status !== 'dead';
    if (candidate && !lineOfSightClear(grid, from, at)) hidden.set(c.id, noSightText(from));
  }
  return hidden;
}

/**
 * The action bar's warning for a queue (3M PR 3): "No line of sight from (x, y) right now" for the first attack or
 * ability on a chosen target that the planner can't see from where the moves queued before it end. Planning doesn't
 * stop it (the target may move); the server wastes it if it's still hidden when it resolves. Null when none.
 */
export function sightWarning(
  grid: BattleGrid, planner: Combatant, queue: readonly PlannedActionEntry[],
  positions: Readonly<Record<string, Position>>,
): string | null {
  if (!hasSightBlockers(grid) || !positions[planner.id]) return null;
  for (let i = 0; i < queue.length; i++) {
    const a = queue[i];
    const ids = a.targetCombatantIds?.length ? a.targetCombatantIds : a.targetCombatantId ? [a.targetCombatantId] : [];
    if (ids.length === 0 || a.type === 'move' || a.type === 'disengage') continue;
    const from = walkQueue(positions[planner.id], queue.slice(0, i), planner.abilities, planner.movementRange, positions, grid).position;
    if (!from) continue;
    const ability = a.type === 'ability' ? planner.abilities.find(x => x.id === a.abilityId) : undefined;
    if (ability?.move?.to === 'target') continue; // Charge checks its target when the run starts; the run is a forecast
    if (ids.some(id => id !== planner.id && positions[id] && !lineOfSightClear(grid, from, positions[id])))
      return `${noSightText(from)} right now`;
  }
  return null;
}

/**
 * The action bar's warning for a queued Melee Attack or Stabilize (their buttons let you aim at anyone; an enemy may come to you): the
 * first one whose target isn't in melee reach of where the moves queued before it end. Null when none.
 */
export function reachWarning(
  grid: BattleGrid, planner: Combatant, queue: readonly PlannedActionEntry[], combatants: readonly Combatant[],
  positions: Readonly<Record<string, Position>>,
): string | null {
  for (let i = 0; i < queue.length; i++) {
    const a = queue[i];
    const target = a.type === 'melee_attack' || a.type === 'stabilize' ? combatants.find(c => c.id === a.targetCombatantId) : undefined;
    if (!target || !positions[target.id]) continue;
    const from = walkQueue(positions[planner.id], queue.slice(0, i), planner.abilities, planner.movementRange, positions, grid).position;
    if (from && !inMeleeReach(grid, from, positions[target.id], MELEE_REACH))
      return a.type === 'stabilize'
        ? `${target.characterName} is out of reach from (${from.x}, ${from.y}): move next to them before you Stabilize`
        : `${target.characterName} is out of melee reach from (${from.x}, ${from.y}): wasted unless they come next to you`;
  }
  return null;
}

/** Who stands on each cell as shown: the first combatant in order (cell key → combatant). */
export function occupantsByCell(combatants: readonly Combatant[], shown: Readonly<Record<string, Position>>): Map<string, Combatant> {
  const byCell = new Map<string, Combatant>();
  for (const c of combatants) {
    const p = shown[c.id];
    if (!p) continue;
    const key = cellKey(p.x, p.y);
    if (!byCell.has(key)) byCell.set(key, c);
  }
  return byCell;
}

/** "Provokes an opportunity attack from Goblin", for a threatened cell's tooltip. */
export function threatText(names: readonly string[]): string {
  const who = names.length === 1 ? names[0] : `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`;
  const attacks = names.length === 1 ? 'an opportunity attack' : 'opportunity attacks';
  return `Provokes ${attacks} from ${who} (if they stay put). Disengage avoids it.`;
}

/**
 * What `self`'s paths go around (SPRINT_3M M8), from planning positions: standing enemies block; standing allies can be
 * passed through but not ended on; bodies (any side, 3M PR 5) can be passed through at +1 movement but not ended on.
 * Sides by combatant type, as on the server for now.
 */
export function obstaclesFor(self: Combatant, combatants: readonly Combatant[], positions: Readonly<Record<string, Position>>): PathObstacles {
  const blocked = new Set<string>();
  const noEnd = new Set<string>();
  const bodies = new Set<string>();
  for (const c of combatants) {
    const p = positions[c.id];
    if (!p || c.id === self.id) continue;
    const key = cellKey(p.x, p.y);
    if (c.status !== 'standing') bodies.add(key);
    else if (c.combatantType === self.combatantType) noEnd.add(key);
    else blocked.add(key);
  }
  for (const key of bodies) noEnd.add(key);
  for (const key of blocked) { noEnd.delete(key); bodies.delete(key); }
  return { blocked, noEnd, bodies };
}

/** The map as the pathfinder sees it (terrain rows, the server's terrain table and the heights, 3M PR 6). */
export function gridOf(
  width: number, height: number, terrain: readonly string[] | undefined, terrainTypes?: readonly TerrainInfo[],
  heights?: readonly (readonly number[])[] | null,
): BattleGrid {
  return gridFor(terrain, width, height, terrainTypes, heights);
}

export function computeHighlights(input: HighlightInput): GridHighlights {
  const { width, height, combatants, positions } = input;
  const grid = gridOf(width, height, input.terrain, input.terrainTypes, input.heights);
  const occupants = occupantsByCell(combatants, input.shownPositions);
  const walk = (c: Combatant, queue: readonly PlannedActionEntry[]) =>
    walkQueue(positions[c.id], queue, c.abilities, c.movementRange, positions, grid);
  const free = (key: string, self: Combatant) => {
    const occupant = occupants.get(key);
    return !occupant || occupant.id === self.id;
  };
  /** Every floor cell within `radius` of `from` (Chebyshev), except `from` itself. */
  const around = (from: Position, radius: number, visit: (x: number, y: number, key: string) => void) => {
    if (radius <= 0) return;
    for (let y = Math.max(0, from.y - radius); y <= Math.min(height - 1, from.y + radius); y++)
      for (let x = Math.max(0, from.x - radius); x <= Math.min(width - 1, from.x + radius); x++)
        if ((x !== from.x || y !== from.y) && isPassable(grid, { x, y })) visit(x, y, cellKey(x, y));
  };
  /** Cells reachable from `from` by path within `budget` (3M.2), around walls and `obstacles`, except `from` itself. */
  const byPath = (from: Position, budget: number, obstacles: PathObstacles, visit: (x: number, y: number, key: string) => void) => {
    if (budget <= 0) return;
    for (const key of reachable(grid, from, budget, obstacles).keys()) {
      if (key === cellKey(from.x, from.y) || obstacles.noEnd.has(key)) continue;
      const [x, y] = key.split(',').map(Number);
      visit(x, y, key);
    }
  };

  const inRange = new Set<string>();
  const threatened = new Map<string, string>();
  let movePath: Position[] = [];
  let movePathForecast = false;
  const mover = input.armed ? null : input.mover; // an armed ability shows its own reach instead
  if (mover) {
    const { combatant, queue, moveType } = mover;
    const blocked = skipsRoundReason(combatant) || blockOf(combatant.blocks, 'move') // Stunned / Rooted (3B.4)
      || queueEnded(queue, combatant.abilities); // nothing follows a prepared reaction (3B.6) or an Escape (H2.2)
    if (!blocked && positions[combatant.id]
        && canAfford(queue, moveType, combatant.maxAp, costsFor(combatant, input.apCosts), combatant.abilities)) {
      const { position, cells } = walk(combatant, queue);
      const from = position!;
      // Reachable cells within the movement left, by path (SPRINT_3M M10), routed from planning positions (M8).
      const obstacles = obstaclesFor(combatant, combatants, positions);
      byPath(from, combatant.movementRange - cells, obstacles, (_x, _y, key) => { if (free(key, combatant)) inRange.add(key); });
      const pathTo = (cell: Position) => pathToward(grid, from, cell, obstacles);

      const hovered = input.hoveredCell;
      if (hovered && inRange.has(cellKey(hovered.x, hovered.y))) {
        movePath = pathTo(hovered);
        movePathForecast = queue.length > 0;
      }

      // Threat preview (3B.6, SPRINT_3B6 X2): enemies standing at planning time whose reach a plain move leaves.
      if (input.showThreats) {
        const threats = combatants
          .filter(c => c.combatantType !== combatant.combatantType && c.status === 'standing' && c.opportunityAttacks
            && !skipsRoundReason(c) && positions[c.id])
          .map(c => ({ id: c.id, name: c.characterName, position: positions[c.id] }));
        if (threats.length > 0) {
          for (const key of inRange) {
            const [x, y] = key.split(',').map(Number);
            const names = provokedBy(pathTo({ x, y }), threats, grid).map(t => t.name);
            if (names.length > 0) threatened.set(key, threatText(names));
          }
        }
      }
    }
  }

  const abilityRange = new Set<string>();
  const abilityMove = new Set<string>();
  const chargePath = new Set<string>();
  if (input.armed) {
    const { ability, user, queue } = input.armed;
    const { position, cells } = walk(user, queue);
    if (position && abilityTakesCell(ability)) {
      // Dash: shown in its own colour, since its cells come on top of the normal movement range.
      byPath(position, ability.move?.maxCells ?? 0, obstaclesFor(user, combatants, positions), (x, y, key) => {
        if (free(key, user) && abilityCellError(ability, position, { x, y }, cells, user.movementRange, grid) === null)
          abilityMove.add(key);
      });
    } else if (position) {
      around(position, ability.targeting.range, (_x, _y, key) => abilityRange.add(key));
    }

    // Charge: from where the queued moves end toward the hovered target until in reach, capped like the server caps it.
    const target = combatants.find(c => c.id === input.hoveredId);
    const move = ability.move;
    const targetPos = target && positions[target.id];
    if (position && target && targetPos && move?.to === 'target' && canTargetWithAbility(user, target, ability)
        && chebyshev(position, targetPos) <= ability.targeting.range) {
      const cap = move.usesMovementBudget ? Math.min(move.maxCells, Math.max(0, user.movementRange - cells)) : move.maxCells;
      const { path } = estimateMoveToTarget(position, targetPos, cap, grid, obstaclesFor(user, combatants, positions));
      for (const p of path.slice(1)) chargePath.add(cellKey(p.x, p.y));
    }
  }

  // Ghosts: cells a queued move (or an ability that moves to a cell) goes to.
  const ghostCells = (plans: Readonly<Record<string, readonly PlannedActionEntry[]>>) => {
    const cells = new Set<string>();
    for (const queue of Object.values(plans))
      for (const a of queue)
        if ((isMoveType(a.type) || a.type === 'ability') && a.targetCell) cells.add(cellKey(a.targetCell.x, a.targetCell.y));
    return cells;
  };
  const ghost = ghostCells(input.myPlans);
  const enemyGhost = ghostCells(input.enemyPlans);
  const ghostSteps: Record<string, number> = {};
  const plan = input.selectedPlan;
  if (plan.length >= 2) {
    plan.forEach((a, i) => {
      if ((isMoveType(a.type) || a.type === 'ability') && a.targetCell) {
        const key = cellKey(a.targetCell.x, a.targetCell.y);
        if (!occupants.has(key)) ghostSteps[key] = i + 1; // the last move there wins
      }
    });
  }

  const classes: Record<string, string> = {};
  const add = (keys: Iterable<string>, name: string) => {
    for (const key of keys) classes[key] = classes[key] ? `${classes[key]} ${name}` : name;
  };
  add(inRange, 'in-range');
  // Where an Escape could follow the move (SPRINT_H2_2 E8).
  add([...inRange].filter(key => { const [x, y] = key.split(',').map(Number); return isEdge(grid, { x, y }); }), 'exit');
  add(abilityRange, 'ability-range');
  add(abilityMove, 'ability-move-range');
  add(chargePath, 'charge-path');
  add(threatened.keys(), 'threatened');
  add(movePath.slice(1).map(p => cellKey(p.x, p.y)), 'path-preview');
  add(ghost, 'ghost');
  add(enemyGhost, 'enemy-ghost');

  const titles: Record<string, string> = Object.fromEntries(threatened);
  if (movePath.length > 1) {
    const end = movePath[movePath.length - 1];
    const key = cellKey(end.x, end.y);
    const what = `${movePathForecast ? 'Forecast path' : 'Path'}: ${movePath.length - 1} ${movePath.length === 2 ? 'cell' : 'cells'}`
      + (movePathForecast ? ' (others may have moved by then)' : '');
    titles[key] = titles[key] ? `${what}. ${titles[key]}` : what;
  }

  // Targets out of sight (3M PR 3) from where the planner's queued moves end: the armed ability's user, else the mover.
  let outOfSight = new Map<string, string>();
  let heightNotes = { highGround: new Map<string, string>(), acrossCliff: new Map<string, string>() };
  const planner = input.armed ?? (input.mover && { user: input.mover.combatant, queue: input.mover.queue, ability: null });
  const plannerAbility = input.armed?.ability ?? null;
  if (planner && !(plannerAbility && (!abilityTakesTargets(plannerAbility) || abilityTakesCell(plannerAbility)))) {
    const from = walk(planner.user, planner.queue).position;
    if (from) {
      outOfSight = outOfSightFrom(grid, from, planner.user, combatants, positions, plannerAbility);
      // Heights (3M PR 6): ▲ where it would attack from above, and melee targets across a cliff. Charge runs first, so
      // where it would strike from isn't where the queue ends: no cliff note for it.
      if (plannerAbility?.move?.to !== 'target')
        heightNotes = heightNotesFrom(grid, from, planner.user, combatants, positions, plannerAbility);
    }
  }

  return {
    inRange, abilityRange, abilityMove, chargePath, threatened, movePath, movePathForecast, ghost, enemyGhost, ghostSteps,
    classes, titles, outOfSight, ...heightNotes, acrossCliffGreyed: plannerAbility !== null,
  };
}
