import { BattleGrid, Cell, hasHeights, hasSightBlockers, heightAt, terrainAt } from './pathfinder';

/**
 * The client's twin of the server's LineOfSight (server/src/RpgGame.Rules/LineOfSight.cs, SPRINT_3M M13): a segment from
 * the centre of one cell to the centre of another, blocked by any cell that blocks sight (walls, thickets) or is taller than
 * both ends (3M PR 6) whose interior it passes through; the end cells
 * never block; where it passes exactly through a grid corner, the two cells that only touch that corner block only if
 * both do. Integers only, in doubled coordinates (a cell (x, y) spans [2x, 2x + 2]; its centre is (2x + 1, 2y + 1)), so
 * the two sides can't disagree on rounding. Symmetric. Both run contracts/line-of-sight-cases.json. Pure: no Angular.
 */

/**
 * A cell whose terrain blocks line of sight: walls and blocks-sight terrain (thickets, 3M PR 5); off the map counts. Higher
 * ground blocks too, depending on who looks ({@link lineOfSightClear}).
 */
export function blocksSight(grid: BattleGrid, p: Cell): boolean {
  return terrainAt(grid, p).blocksSight;
}

/** Whether `a` and `b` can see each other. */
export function lineOfSightClear(grid: BattleGrid, a: Cell, b: Cell): boolean {
  if ((a.x === b.x && a.y === b.y) || (!hasSightBlockers(grid) && !hasHeights(grid))) return true;
  // Higher ground (SPRINT_3M M21 #10): a cell taller than both ends blocks, like a wall. Symmetric.
  const eye = Math.max(heightAt(grid, a), heightAt(grid, b));
  const blocks = (p: Cell) => blocksSight(grid, p) || heightAt(grid, p) > eye;

  const ax = 2 * a.x + 1, ay = 2 * a.y + 1;
  const dx = 2 * (b.x - a.x), dy = 2 * (b.y - a.y);
  // Which side of the line a doubled point is on: 0 on it, the sign tells the side.
  const side = (px: number, py: number) => dx * (py - ay) - dy * (px - ax);

  const minX = Math.min(a.x, b.x), maxX = Math.max(a.x, b.x);
  const minY = Math.min(a.y, b.y), maxY = Math.max(a.y, b.y);

  // Cells whose interior the line passes through: some corner strictly on each side.
  for (let y = minY; y <= maxY; y++) {
    for (let x = minX; x <= maxX; x++) {
      if ((x === a.x && y === a.y) || (x === b.x && y === b.y)) continue;
      if (!blocks({ x, y })) continue;
      const s = [side(2 * x, 2 * y), side(2 * x + 2, 2 * y), side(2 * x, 2 * y + 2), side(2 * x + 2, 2 * y + 2)];
      if (Math.min(...s) < 0 && Math.max(...s) > 0) return false;
    }
  }

  // Grid corners the segment passes exactly through: the two side cells there block only together.
  if (dx === 0 || dy === 0) return true;
  const sameSign = (dx > 0) === (dy > 0);
  for (let py = minY + 1; py <= maxY; py++) {
    for (let px = minX + 1; px <= maxX; px++) {
      if (side(2 * px, 2 * py) !== 0) continue;
      const [s1, s2]: [Cell, Cell] = sameSign
        ? [{ x: px, y: py - 1 }, { x: px - 1, y: py }]
        : [{ x: px - 1, y: py - 1 }, { x: px, y: py }];
      if (blocks(s1) && blocks(s2)) return false;
    }
  }
  return true;
}
