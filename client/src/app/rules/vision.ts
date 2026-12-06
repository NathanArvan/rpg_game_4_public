import { MAX_HEIGHT_RANGE_BONUS, withinRange } from './elevation';
import { lineOfSightClear } from './line-of-sight';
import { BattleGrid, Cell, cellKey } from './pathfinder';

/**
 * The client's twin of the server's Vision (server/src/RpgGame.Rules/Vision.cs, SPRINT_3C V2): a viewer at `from` sees
 * `to` when it's within its vision range (Chebyshev) plus the high-ground range bonus, and the line of sight is clear.
 * Pinned to the server by contracts/vision-cases.json. Pure: no Angular.
 *
 * The server decides which enemies each player is sent; the client uses this only to draw the fog (V4), so the two must
 * agree on which cells are lit.
 */

/** How far a Downed or Stable combatant sees (V1): adjacent cells only. */
export const DOWNED_VISION_RANGE = 1;

/** Whether a viewer at `from` with `visionRange` sees `to`. */
export function sees(grid: BattleGrid, from: Cell, visionRange: number, to: Cell): boolean {
  if (from.x === to.x && from.y === to.y) return true;
  if (visionRange <= 0) return false;
  return withinRange(grid, from, to, visionRange) && lineOfSightClear(grid, from, to);
}

/** How far a combatant sees right now (V1): its vision standing, adjacent cells when down, nothing dead. */
export function visionRangeOf(c: { status: string; visionRange: number }): number {
  switch (c.status) {
    case 'standing': return c.visionRange;
    case 'downed':
    case 'stable': return DOWNED_VISION_RANGE;
    default: return 0;
  }
}

/** A viewer's eyes: where it stands and how far it sees. */
export interface Eye {
  cell: Cell;
  range: number;
}

/**
 * Every cell some eye sees, as `cellKey`s (the fog is every other cell). An eye with range 0 sees nothing. Each eye only looks within its range plus the
 * largest height bonus, so a 60×60 map with a few eyes stays cheap.
 */
export function visibleCells(grid: BattleGrid, eyes: readonly Eye[]): Set<string> {
  const lit = new Set<string>();
  for (const eye of eyes) {
    if (eye.range <= 0) continue; // the dead see nothing, not even their own cell
    const reach = eye.range + MAX_HEIGHT_RANGE_BONUS;
    for (let y = Math.max(0, eye.cell.y - reach); y <= Math.min(grid.height - 1, eye.cell.y + reach); y++) {
      for (let x = Math.max(0, eye.cell.x - reach); x <= Math.min(grid.width - 1, eye.cell.x + reach); x++) {
        const key = `${x},${y}`;
        if (lit.has(key)) continue;
        if (sees(grid, eye.cell, eye.range, { x, y })) lit.add(key);
      }
    }
  }
  return lit;
}

export { cellKey };
