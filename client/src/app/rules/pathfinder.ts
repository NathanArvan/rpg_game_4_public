/**
 * The client's twin of the server's Pathfinder (server/src/RpgGame.Rules/Pathfinder.cs, SPRINT_3M M8–M12): 8-direction
 * steps, shortest by cost, no corner cutting, the same tie-break. Line for line where possible; both run
 * contracts/pathfinding-cases.json, so a rule only one side has fails CI. Pure: no Angular.
 */

export interface Cell {
  x: number;
  y: number;
}

/**
 * One kind of terrain (SPRINT_3M M20), as the server sends it on `MapDto.terrainTypes`: stepping in costs `moveCost`
 * movement points (null: it can't be entered); `blocksSight` cells block line of sight like walls.
 */
export interface TerrainInfo {
  code: string;
  name: string;
  moveCost: number | null;
  blocksMovement: boolean;
  blocksSight: boolean;
}

export const FLOOR = '.';
export const WALL = '#';

/**
 * Floor and wall, the only terrain until the server's table arrives (`MapDto.terrainTypes`). Every other code and every
 * cost comes from the server, never from here (SPRINT_3M Risks: the client never hard-codes a number the server sends).
 */
export const BASIC_TERRAIN: readonly TerrainInfo[] = [
  { code: FLOOR, name: 'Floor', moveCost: 1, blocksMovement: false, blocksSight: false },
  { code: WALL, name: 'Wall', moveCost: null, blocksMovement: true, blocksSight: true },
];

/**
 * Extra movement to step onto a body (the server's RulesConfig.BodyMoveCost, SPRINT_3M B1 / M20), pinned by
 * contracts/terrain-types.json and the shared pathfinding cases.
 */
export const BODY_MOVE_COST = 1;

/**
 * Extra movement to step up one level (the server's RulesConfig.SlopeUpCost, SPRINT_3M M21 #3); two or more levels is a
 * cliff. Pinned by contracts/terrain-types.json (`elevation`) and the shared pathfinding cases.
 */
export const SLOPE_UP_COST = 1;

/** What lies between two neighbouring cells (ELEVATION.md §4): flat, a slope (one level) or a cliff (two or more). */
export type EdgeKind = 'flat' | 'slope' | 'cliff';

/** The battlefield: its size, terrain rows and the terrain table, as sent on the map (3M.2, 3M PR 5). */
export interface BattleGrid {
  width: number;
  height: number;
  /** One string per row, top first. Empty: every cell is floor. */
  terrain: readonly string[];
  /** The terrain table by code (the server's); absent: {@link BASIC_TERRAIN}. */
  types?: ReadonlyMap<string, TerrainInfo>;
  /** Height level (0–9) by row then column (3M PR 6, `MapDto.heights`); absent or null: flat. */
  heights?: readonly (readonly number[])[] | null;
}

const BASIC_TYPES: ReadonlyMap<string, TerrainInfo> = terrainTable(BASIC_TERRAIN);
const FLOOR_INFO = BASIC_TYPES.get(FLOOR)!;
const WALL_INFO = BASIC_TYPES.get(WALL)!;

/** The terrain table by code; floor and wall are always in it. */
export function terrainTable(types: readonly TerrainInfo[] | null | undefined): ReadonlyMap<string, TerrainInfo> {
  const table = new Map<string, TerrainInfo>((BASIC_TERRAIN).map(t => [t.code, t]));
  for (const t of types ?? []) table.set(t.code, t);
  return table;
}

type Heights = readonly (readonly number[])[] | null | undefined;

/** A map with no walls: every cell floor (at the given heights, if any). */
export function blankGrid(width: number, height: number, types?: readonly TerrainInfo[] | null, heights?: Heights): BattleGrid {
  return { width, height, terrain: [], types: types?.length ? terrainTable(types) : undefined, heights: heights?.length ? heights : null };
}

/** The map from its terrain rows (their size is the map's), the server's terrain table and the heights (3M PR 6). */
export function gridFromTerrain(terrain: readonly string[], types?: readonly TerrainInfo[] | null, heights?: Heights): BattleGrid {
  return {
    width: terrain[0]?.length ?? 0, height: terrain.length, terrain,
    types: types?.length ? terrainTable(types) : undefined, heights: heights?.length ? heights : null,
  };
}

/** The map from its rows when it has any, else a blank `width` × `height` one. */
export function gridFor(
  terrain: readonly string[] | null | undefined, width: number, height: number, types?: readonly TerrainInfo[] | null,
  heights?: Heights,
): BattleGrid {
  return terrain?.length ? gridFromTerrain(terrain, types, heights) : blankGrid(width, height, types, heights);
}

/** Height rows as digits ("0120", ELEVATION.md §8), the way map files and the shared fixtures write them. */
export function parseHeights(rows: readonly string[] | null | undefined): number[][] | null {
  return rows?.length ? rows.map(r => [...r].map(c => c.charCodeAt(0) - 48)) : null;
}

/** The height level of `p` (3M PR 6); a combatant stands on its cell. Off the map, or a flat map: 0. */
export function heightAt(grid: BattleGrid, p: Cell): number {
  return inBounds(grid, p) ? grid.heights?.[p.y]?.[p.x] ?? 0 : 0;
}

/** Whether any cell is above 0. */
export function hasHeights(grid: BattleGrid): boolean {
  return !!grid.heights?.some(row => row.some(h => h !== 0));
}

/** The edge between two neighbouring cells, from their height difference (SPRINT_3M M21 #2). */
export function edgeKind(grid: BattleGrid, a: Cell, b: Cell): EdgeKind {
  const d = Math.abs(heightAt(grid, a) - heightAt(grid, b));
  return d === 0 ? 'flat' : d === 1 ? 'slope' : 'cliff';
}

/** A cell on the map's edge, where a combatant can Escape from (SPRINT_H2_2 E2; the server's BattleMap.IsEdge). */
export function isEdge(grid: BattleGrid, p: Cell): boolean {
  return inBounds(grid, p) && (p.x === 0 || p.y === 0 || p.x === grid.width - 1 || p.y === grid.height - 1);
}

export function inBounds(grid: BattleGrid, p: Cell): boolean {
  return p.x >= 0 && p.y >= 0 && p.x < grid.width && p.y < grid.height;
}

/** The terrain at `p`: off the map counts as a wall, an unknown code as floor. */
export function terrainAt(grid: BattleGrid, p: Cell): TerrainInfo {
  if (!inBounds(grid, p)) return WALL_INFO;
  const code = grid.terrain[p.y]?.[p.x];
  if (code === undefined || code === FLOOR) return FLOOR_INFO;
  return (grid.types ?? BASIC_TYPES).get(code) ?? FLOOR_INFO;
}

/** A wall cell. Off the map counts as a wall. */
export function isWall(grid: BattleGrid, p: Cell): boolean {
  return terrainAt(grid, p).code === WALL;
}

/** A cell that can't be entered (walls, deep water, chasms; off the map counts). */
export function blocksMovement(grid: BattleGrid, p: Cell): boolean {
  return terrainAt(grid, p).blocksMovement;
}

/** A cell something can stand on: on the map and not blocking movement. */
export function isPassable(grid: BattleGrid, p: Cell): boolean {
  return inBounds(grid, p) && !blocksMovement(grid, p);
}

export function hasWalls(grid: BattleGrid): boolean {
  return grid.terrain.some(row => row.includes(WALL));
}

/** Whether any cell blocks sight (walls, thickets): a map without one lets everyone see everyone. */
export function hasSightBlockers(grid: BattleGrid): boolean {
  if (grid.terrain.length === 0) return false;
  const blockers = [...(grid.types ?? BASIC_TYPES).values()].filter(t => t.blocksSight).map(t => t.code);
  return grid.terrain.some(row => blockers.some(code => row.includes(code)));
}

/** Every cell plain floor at one height: paths are straight lines and cost their length. */
export function isPlain(grid: BattleGrid): boolean {
  return !hasHeights(grid) && grid.terrain.every(row => /^\.*$/.test(row));
}

/**
 * A terrain cell's tooltip (3M PR 5): "Shallow water — costs 2", "Thicket — costs 2, blocks sight", "Deep water — can't
 * be crossed". Null for plain floor.
 */
export function describeTerrain(t: TerrainInfo): string | null {
  if (t.code === FLOOR) return null;
  if (t.code === WALL) return 'Wall';
  const parts = [t.blocksMovement ? "can't be crossed" : `costs ${t.moveCost}`];
  if (t.blocksSight) parts.push('blocks sight');
  else if (t.blocksMovement) parts.push('can be seen across');
  return `${t.name} — ${parts.join(', ')}`;
}

export const cellKey = (p: Cell): string => `${p.x},${p.y}`;

/**
 * Combatants a path respects, from the mover's point of view (M8): `blocked` cells (standing enemies) can't be entered
 * or cut past diagonally; `noEnd` cells (allies and bodies) can be passed through but aren't picked as the end of a
 * detour; `bodies` (Downed, Stable or Dead, any side; also in `noEnd`) cost {@link BODY_MOVE_COST} extra to step into
 * (3M PR 5). Keys are {@link cellKey}s.
 */
export interface PathObstacles {
  blocked: ReadonlySet<string>;
  noEnd: ReadonlySet<string>;
  bodies?: ReadonlySet<string>;
}

export const NO_OBSTACLES: PathObstacles = { blocked: new Set(), noEnd: new Set() };

/** The 8 directions clockwise from north (north is y − 1). */
const CLOCKWISE: readonly [number, number][] = [[0, -1], [1, -1], [1, 0], [1, 1], [0, 1], [-1, 1], [-1, 0], [-1, -1]];

/**
 * Cost of stepping from `a` to its neighbour `b` (SPRINT_3M M20): the terrain cost of the cell stepped into (the same
 * diagonally), plus {@link BODY_MOVE_COST} if a body lies there, plus {@link SLOPE_UP_COST} going one level up (M21).
 * Only meaningful for a step {@link canStep} allows.
 */
export function stepCost(grid: BattleGrid, a: Cell, b: Cell, obstacles?: PathObstacles): number {
  return (terrainAt(grid, b).moveCost ?? 0)
    + (obstacles?.bodies?.has(cellKey(b)) ? BODY_MOVE_COST : 0)
    + (heightAt(grid, b) - heightAt(grid, a) === 1 ? SLOPE_UP_COST : 0);
}

/** The total step cost of walking `path` (its first cell is where the walk starts). */
export function costOf(grid: BattleGrid, path: readonly Cell[], obstacles?: PathObstacles): number {
  let cost = 0;
  for (let i = 1; i < path.length; i++) cost += stepCost(grid, path[i - 1], path[i], obstacles);
  return cost;
}

function enterable(grid: BattleGrid, p: Cell, obstacles: PathObstacles): boolean {
  return isPassable(grid, p) && !obstacles.blocked.has(cellKey(p));
}

/** `to` can be entered from its neighbour `from`: enterable and not a cliff away (M21 #5). */
function steppable(grid: BattleGrid, from: Cell, to: Cell, obstacles: PathObstacles): boolean {
  return enterable(grid, to, obstacles) && edgeKind(grid, from, to) !== 'cliff';
}

/**
 * Whether a single step from `a` to the neighbouring `b` is legal: no cliff, and no corner cutting past walls, blockers
 * or cliffs (a diagonal needs both orthogonal cells steppable from `a`, ELEVATION.md §4.1).
 */
export function canStep(grid: BattleGrid, a: Cell, b: Cell, obstacles: PathObstacles = NO_OBSTACLES): boolean {
  const dx = b.x - a.x, dy = b.y - a.y;
  if ((dx === 0 && dy === 0) || Math.abs(dx) > 1 || Math.abs(dy) > 1) return false;
  if (!steppable(grid, a, b, obstacles)) return false;
  if (dx !== 0 && dy !== 0
    && (!steppable(grid, a, { x: a.x + dx, y: a.y }, obstacles) || !steppable(grid, a, { x: a.x, y: a.y + dy }, obstacles)))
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
      const nd = du + stepCost(grid, v, u, obstacles);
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
      const nd = du + stepCost(grid, u, v, obstacles);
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
      if (dn >= 0 && dn + stepCost(grid, here, n, obstacles) === dHere) { next = n; break; }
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
