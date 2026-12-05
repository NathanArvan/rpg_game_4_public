/**
 * The client's twin of the server's Pathfinder (server/src/RpgGame.Rules/Pathfinder.cs, SPRINT_3M M8–M12): 8-direction
 * steps, shortest by cost, no corner cutting, the same tie-break. Line for line where possible; both run
 * contracts/pathfinding-cases.json, so a rule only one side has fails CI. Pure: no Angular.
 */

export interface Cell {
  x: number;
  y: number;
}

/** The battlefield: its size and terrain rows ('.' floor, '#' wall), as sent on the map (3M.2). */
export interface BattleGrid {
  width: number;
  height: number;
  /** One string per row, top first. Empty: every cell is floor. */
  terrain: readonly string[];
}

export const FLOOR = '.';
export const WALL = '#';

/** A map with no walls. */
export function blankGrid(width: number, height: number): BattleGrid {
  return { width, height, terrain: [] };
}

/** The map from its terrain rows; their size is the map's. */
export function gridFromTerrain(terrain: readonly string[]): BattleGrid {
  return { width: terrain[0]?.length ?? 0, height: terrain.length, terrain };
}

export function inBounds(grid: BattleGrid, p: Cell): boolean {
  return p.x >= 0 && p.y >= 0 && p.x < grid.width && p.y < grid.height;
}

/** A wall cell. Off the map counts as a wall. */
export function isWall(grid: BattleGrid, p: Cell): boolean {
  if (!inBounds(grid, p)) return true;
  const row = grid.terrain[p.y];
  return row !== undefined && row[p.x] === WALL;
}

/** A cell something can stand on: on the map and not a wall. */
export function isPassable(grid: BattleGrid, p: Cell): boolean {
  return inBounds(grid, p) && !isWall(grid, p);
}

export function hasWalls(grid: BattleGrid): boolean {
  return grid.terrain.some(row => row.includes(WALL));
}

export const cellKey = (p: Cell): string => `${p.x},${p.y}`;

/**
 * Combatants a path respects, from the mover's point of view (M8): `blocked` cells (standing enemies, bodies) can't be
 * entered or cut past diagonally; `noEnd` cells (allies) can be passed through but aren't picked as the end of a detour.
 * Keys are {@link cellKey}s.
 */
export interface PathObstacles {
  blocked: ReadonlySet<string>;
  noEnd: ReadonlySet<string>;
}

export const NO_OBSTACLES: PathObstacles = { blocked: new Set(), noEnd: new Set() };

/** The 8 directions clockwise from north (north is y − 1). */
const CLOCKWISE: readonly [number, number][] = [[0, -1], [1, -1], [1, 0], [1, 1], [0, 1], [-1, 1], [-1, 0], [-1, -1]];

/** Cost of stepping from `a` to its neighbour `b`, ignoring who stands where: 1 until terrain costs (3M PR 5). */
export function stepCost(_grid: BattleGrid, _a: Cell, _b: Cell): number {
  return 1;
}

function enterable(grid: BattleGrid, p: Cell, obstacles: PathObstacles): boolean {
  return isPassable(grid, p) && !obstacles.blocked.has(cellKey(p));
}

/** Whether a single step from `a` to the neighbouring `b` is legal (no corner cutting). */
export function canStep(grid: BattleGrid, a: Cell, b: Cell, obstacles: PathObstacles = NO_OBSTACLES): boolean {
  const dx = b.x - a.x, dy = b.y - a.y;
  if ((dx === 0 && dy === 0) || Math.abs(dx) > 1 || Math.abs(dy) > 1) return false;
  if (!enterable(grid, b, obstacles)) return false;
  if (dx !== 0 && dy !== 0
    && (!enterable(grid, { x: a.x + dx, y: a.y }, obstacles) || !enterable(grid, { x: a.x, y: a.y + dy }, obstacles)))
    return false;
  return true;
}

const index = (grid: BattleGrid, p: Cell) => p.y * grid.width + p.x;
const cellAt = (grid: BattleGrid, i: number): Cell => ({ x: i % grid.width, y: Math.floor(i / grid.width) });
const same = (a: Cell, b: Cell) => a.x === b.x && a.y === b.y;
const chebyshevDistance = (a: Cell, b: Cell) => Math.max(Math.abs(a.x - b.x), Math.abs(a.y - b.y));
const manhattan = (a: Cell, b: Cell) => Math.abs(a.x - b.x) + Math.abs(a.y - b.y);

/**
 * The cheapest path from `from` to `to`, both included, or null when there is none (the target is off the map, a wall,
 * blocked or walled off). `[from]` when they're the same cell.
 */
export function findPath(grid: BattleGrid, from: Cell, to: Cell, obstacles: PathObstacles = NO_OBSTACLES): Cell[] | null {
  if (same(from, to)) return [from];
  if (!enterable(grid, to, obstacles)) return null;
  const dist = distancesTo(grid, to, from, obstacles);
  if (!inBounds(grid, from) || dist[index(grid, from)] < 0) return null;
  return walk(grid, from, to, dist, obstacles);
}

/** The cost of {@link findPath}, or null when there is no path. */
export function pathCost(grid: BattleGrid, from: Cell, to: Cell, obstacles: PathObstacles = NO_OBSTACLES): number | null {
  if (same(from, to)) return 0;
  if (!enterable(grid, to, obstacles) || !inBounds(grid, from)) return null;
  const d = distancesTo(grid, to, from, obstacles)[index(grid, from)];
  return d < 0 ? null : d;
}

/**
 * A path toward `to` even when combatants wall it off (M8): the path to it if there is one, else the path to the
 * reachable cell closest to it (Chebyshev distance, then path cost, then most in line, then top-to-bottom,
 * left-to-right), never ending a detour on a `noEnd` cell. `[from]` if nothing gets closer than standing still.
 */
export function pathToward(grid: BattleGrid, from: Cell, to: Cell, obstacles: PathObstacles = NO_OBSTACLES): Cell[] {
  const direct = findPath(grid, from, to, obstacles);
  if (direct) return direct;
  const dist = distancesFrom(grid, from, obstacles, Infinity);
  let best = from;
  let bestKey = [chebyshevDistance(from, to), 0, manhattan(from, to), from.y, from.x];
  for (let i = 0; i < dist.length; i++) {
    if (dist[i] < 0) continue;
    const cell = cellAt(grid, i);
    if (same(cell, from) || obstacles.noEnd.has(cellKey(cell))) continue;
    const key = [chebyshevDistance(cell, to), dist[i], manhattan(cell, to), cell.y, cell.x];
    if (compareKeys(key, bestKey) < 0) { best = cell; bestKey = key; }
  }
  return same(best, from) ? [from] : findPath(grid, from, best, obstacles)!;
}

/**
 * Every cell reachable from `from` for at most `budget`, with its cost (`from` itself at 0), keyed by {@link cellKey}.
 * `noEnd` cells are included: callers that want only places to end a move skip them.
 */
export function reachable(grid: BattleGrid, from: Cell, budget: number, obstacles: PathObstacles = NO_OBSTACLES): Map<string, number> {
  const dist = distancesFrom(grid, from, obstacles, Math.max(0, budget));
  const result = new Map<string, number>();
  for (let i = 0; i < dist.length; i++) if (dist[i] >= 0) result.set(cellKey(cellAt(grid, i)), dist[i]);
  if (!inBounds(grid, from)) result.set(cellKey(from), 0);
  return result;
}

// ----- Internals -----

function compareKeys(a: readonly number[], b: readonly number[]): number {
  for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return a[i] - b[i];
  return 0;
}

/** A small binary heap of (cell index, cost), cheapest first; ties in insertion order don't matter (distances are unique). */
class Heap {
  private items: [number, number][] = [];
  get size() { return this.items.length; }
  push(i: number, d: number) {
    const a = this.items;
    a.push([i, d]);
    let n = a.length - 1;
    while (n > 0) {
      const p = (n - 1) >> 1;
      if (a[p][1] <= a[n][1]) break;
      [a[p], a[n]] = [a[n], a[p]];
      n = p;
    }
  }
  pop(): [number, number] {
    const a = this.items;
    const top = a[0];
    const last = a.pop()!;
    if (a.length > 0) {
      a[0] = last;
      let n = 0;
      for (;;) {
        const l = 2 * n + 1, r = l + 1;
        let m = n;
        if (l < a.length && a[l][1] < a[m][1]) m = l;
        if (r < a.length && a[r][1] < a[m][1]) m = r;
        if (m === n) break;
        [a[m], a[n]] = [a[n], a[m]];
        n = m;
      }
    }
    return top;
  }
}

/** Dijkstra from `target` backwards: cost of the cheapest path from each cell to it (−1 = none). Stops once `stopAt` settles. */
function distancesTo(grid: BattleGrid, target: Cell, stopAt: Cell | null, obstacles: PathObstacles): number[] {
  const dist = new Array<number>(grid.width * grid.height).fill(-1);
  if (!inBounds(grid, target)) return dist;
  if (stopAt && !inBounds(grid, stopAt)) stopAt = null;
  const heap = new Heap();
  dist[index(grid, target)] = 0;
  heap.push(index(grid, target), 0);
  while (heap.size > 0) {
    const [ui, du] = heap.pop();
    if (du !== dist[ui]) continue;
    const u = cellAt(grid, ui);
    if (stopAt && same(u, stopAt)) break;
    if (!same(u, target) && !enterable(grid, u, obstacles)) continue;
    for (const [dx, dy] of CLOCKWISE) {
      const v = { x: u.x - dx, y: u.y - dy };
      if (!inBounds(grid, v)) continue;
      if (!(stopAt && same(v, stopAt)) && !enterable(grid, v, obstacles)) continue;
      if (!canStep(grid, v, u, obstacles)) continue;
      const nd = du + stepCost(grid, v, u);
      const vi = index(grid, v);
      if (dist[vi] >= 0 && dist[vi] <= nd) continue;
      dist[vi] = nd;
      heap.push(vi, nd);
    }
  }
  return dist;
}

/** Dijkstra from `from`: cost of the cheapest path to each cell (−1 = none or over budget). */
function distancesFrom(grid: BattleGrid, from: Cell, obstacles: PathObstacles, budget: number): number[] {
  const dist = new Array<number>(grid.width * grid.height).fill(-1);
  if (!inBounds(grid, from)) return dist;
  const heap = new Heap();
  dist[index(grid, from)] = 0;
  heap.push(index(grid, from), 0);
  while (heap.size > 0) {
    const [ui, du] = heap.pop();
    if (du !== dist[ui]) continue;
    const u = cellAt(grid, ui);
    for (const [dx, dy] of CLOCKWISE) {
      const v = { x: u.x + dx, y: u.y + dy };
      if (!canStep(grid, u, v, obstacles)) continue;
      const nd = du + stepCost(grid, u, v);
      if (nd > budget) continue;
      const vi = index(grid, v);
      if (dist[vi] >= 0 && dist[vi] <= nd) continue;
      dist[vi] = nd;
      heap.push(vi, nd);
    }
  }
  return dist;
}

/** Walks a distance-to-target field from `from`, breaking ties by the M9 preference. */
function walk(grid: BattleGrid, from: Cell, to: Cell, dist: readonly number[], obstacles: PathObstacles): Cell[] {
  const path = [from];
  let here = from;
  while (!same(here, to)) {
    const dHere = dist[index(grid, here)];
    let next: Cell | null = null;
    for (const [dx, dy] of preference(here, to)) {
      const n = { x: here.x + dx, y: here.y + dy };
      if (!canStep(grid, here, n, obstacles)) continue;
      const dn = dist[index(grid, n)];
      if (dn >= 0 && dn + stepCost(grid, here, n) === dHere) { next = n; break; }
    }
    if (!next) throw new Error(`Pathfinder lost the way at (${here.x}, ${here.y})`);
    here = next;
    path.push(here);
  }
  return path;
}

/** The M9 order: the straight-line step, then the two that keep one of its axes, then the rest; each clockwise from north. */
export function preference(here: Cell, to: Cell): [number, number][] {
  const straight: [number, number] = [Math.sign(to.x - here.x), Math.sign(to.y - here.y)];
  const isStraight = (d: readonly [number, number]) => d[0] === straight[0] && d[1] === straight[1];
  const keeps = CLOCKWISE.filter(d => !isStraight(d) && keepsAxis(d, straight));
  const rest = CLOCKWISE.filter(d => !isStraight(d) && !keepsAxis(d, straight));
  return [straight, ...keeps, ...rest];
}

function keepsAxis(d: readonly [number, number], s: readonly [number, number]): boolean {
  if (s[0] !== 0 && s[1] !== 0) return (d[0] === s[0] && d[1] === 0) || (d[0] === 0 && d[1] === s[1]);
  if (s[0] !== 0) return d[0] === s[0] && d[1] !== 0;
  if (s[1] !== 0) return d[1] === s[1] && d[0] !== 0;
  return false;
}
