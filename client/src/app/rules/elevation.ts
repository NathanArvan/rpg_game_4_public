import { BattleGrid, Cell, edgeKind, heightAt } from './pathfinder';

/**
 * The client's twin of the server's Elevation rules (server/src/RpgGame.Rules/Elevation.cs, SPRINT_3M M21): melee reach
 * counts heights, anything with a range reaches further from above, and attacking from above adds to hit. "Higher" means
 * the attacker's cell minus the target's. The numbers are the server's, pinned by contracts/terrain-types.json
 * (`elevation`). Pure: no Angular.
 */

/** Melee needs the two cells at most this many levels apart (M21 #7): not across a cliff. */
export const MAX_MELEE_HEIGHT_DIFFERENCE = 1;
/** Accuracy for attacking from higher ground (M21 #6). */
export const HIGH_GROUND_ACCURACY = 2;
/** The most range standing higher adds: +1 per level above the target (M21 #8). */
export const MAX_HEIGHT_RANGE_BONUS = 3;

const chebyshev = (a: Cell, b: Cell) => Math.max(Math.abs(a.x - b.x), Math.abs(a.y - b.y));

/** How many levels `from` stands above `to` (negative below). */
export function heightAbove(grid: BattleGrid, from: Cell, to: Cell): number {
  return heightAt(grid, from) - heightAt(grid, to);
}

/** Within `reach` and at most one level apart: no melee up or down a cliff. */
export function inMeleeReach(grid: BattleGrid, a: Cell, b: Cell, reach: number): boolean {
  return chebyshev(a, b) <= reach && Math.abs(heightAbove(grid, a, b)) <= MAX_MELEE_HEIGHT_DIFFERENCE;
}

/** Adjacent but across a cliff: the reason a melee target is out of reach ("Can't reach across a cliff"). */
export function acrossCliff(grid: BattleGrid, a: Cell, b: Cell, reach: number): boolean {
  return chebyshev(a, b) <= reach && Math.abs(heightAbove(grid, a, b)) > MAX_MELEE_HEIGHT_DIFFERENCE;
}

/** +1 range per level above the target, at most {@link MAX_HEIGHT_RANGE_BONUS}. */
export function rangeBonus(grid: BattleGrid, from: Cell, to: Cell): number {
  return Math.min(MAX_HEIGHT_RANGE_BONUS, Math.max(0, heightAbove(grid, from, to)));
}

/** Within `range` plus the high-ground range bonus. */
export function withinRange(grid: BattleGrid, from: Cell, to: Cell, range: number): boolean {
  return chebyshev(from, to) <= range + rangeBonus(grid, from, to);
}

/** The hit bonus: {@link HIGH_GROUND_ACCURACY} from higher ground, else 0. */
export function heightAccuracy(grid: BattleGrid, attacker: Cell, target: Cell): number {
  return heightAbove(grid, attacker, target) >= 1 ? HIGH_GROUND_ACCURACY : 0;
}

/**
 * A cell's height in words for tooltips (3M PR 6): "Height 2". Null on a flat map. Slopes and cliffs to the neighbours
 * aren't listed: the canvas draws them.
 */
export function describeHeight(grid: BattleGrid, p: Cell, flat: boolean): string | null {
  return flat ? null : `Height ${heightAt(grid, p)}`;
}

export { edgeKind };
