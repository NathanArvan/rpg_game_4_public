/**
 * The client's twin of the server's ley points (server/src/RpgGame.Rules/Ley.cs: LeyPoint.FromSpec + LeyField.Compile,
 * SPRINT_3M M15): a map's ley points, as authored, compiled to what each cell carries. Line for line where possible; both
 * run contracts/ley-field-cases.json, so a rule only one side has fails CI. Pure: no Angular.
 */
import { BattleGrid, Cell, isPassable } from './pathfinder';

/** A ley point as authored (the wire's LeyPointDto). */
export interface LeyPointSpec {
  id: string;
  /** 'point' | 'area' | 'line' | 'all'. */
  shape: string;
  power: number;
  /** An aspect, or null for raw energy. */
  aspect: string | null;
  at: Cell | null;
  radius: number | null;
  path: Cell[] | null;
}

/** The aspect table the server sends on the map (SPRINT_3M M15 (a)). */
export interface AspectTable {
  names: readonly string[];
  /** Opposed pairs. */
  opposed: readonly (readonly string[])[];
}

/** The server's table (RulesConfig.Aspects / OpposedAspects), for tests and before a map arrives. */
export const DEFAULT_ASPECTS: AspectTable = {
  names: ['flame', 'stone', 'water', 'metal', 'wood', 'wind', 'holy', 'unholy', 'death', 'life', 'order', 'chaos'],
  opposed: [['life', 'death'], ['holy', 'unholy'], ['order', 'chaos'], ['flame', 'water'], ['wood', 'metal'], ['stone', 'wind']],
};

export interface LeyAspect {
  name: string;
  power: number;
}

/** What a cell carries (LEY_LINES.md §3.1): the highest power there, and each aspect there with its power. */
export interface LeyCell {
  power: number;
  aspects: LeyAspect[];
  /** Every ley point covering the cell, in map order, as authored (for tooltips: "Grove — life, power 2"). */
  points: LeyPointSpec[];
}

/** A compiled field: cell key ("x,y") → what it carries. */
export type LeyField = ReadonlyMap<string, LeyCell>;

export const EMPTY_LEY_FIELD: LeyField = new Map();

const key = (c: Cell) => `${c.x},${c.y}`;

/** What ley energy surfaces at the cell, or undefined. */
export function leyAt(field: LeyField | undefined, cell: Cell | undefined | null): LeyCell | undefined {
  return cell && field ? field.get(key(cell)) : undefined;
}

/** d·i/n rounded half away from zero, in integers. */
function roundedShare(d: number, i: number, n: number): number {
  return Math.sign(d) * Math.floor((2 * Math.abs(d) * i + n) / (2 * n));
}

/**
 * The cells of a line through the waypoints (L18): each segment takes max(|dx|, |dy|) steps, cell i at the start plus
 * dx·i/n and dy·i/n rounded half away from zero; a diagonal step first adds the cell beside it on the same row.
 */
export function lineCells(waypoints: readonly Cell[]): Cell[] {
  if (waypoints.length === 0) return [];
  let previous = waypoints[0];
  const cells: Cell[] = [previous];
  for (let w = 1; w < waypoints.length; w++) {
    const a = waypoints[w - 1], b = waypoints[w];
    const dx = b.x - a.x, dy = b.y - a.y;
    const n = Math.max(Math.abs(dx), Math.abs(dy));
    for (let i = 1; i <= n; i++) {
      const next = { x: a.x + roundedShare(dx, i, n), y: a.y + roundedShare(dy, i, n) };
      if (next.x !== previous.x && next.y !== previous.y) cells.push({ x: next.x, y: previous.y });
      cells.push(next);
      previous = next;
    }
  }
  return cells;
}

/** A ley point's floor cells on the grid, in shape order, no repeats (walls and cells off the map are skipped). */
export function leyPointCells(point: LeyPointSpec, grid: BattleGrid): Cell[] {
  const cells: Cell[] = [];
  const seen = new Set<string>();
  const add = (c: Cell) => {
    if (isPassable(grid, c) && !seen.has(key(c))) {
      seen.add(key(c));
      cells.push(c);
    }
  };
  switch (point.shape) {
    case 'point':
      if (point.at) add(point.at);
      break;
    case 'area': {
      const at = point.at, r = point.radius ?? 0;
      if (at) for (let y = at.y - r; y <= at.y + r; y++) for (let x = at.x - r; x <= at.x + r; x++) add({ x, y });
      break;
    }
    case 'line':
      for (const c of lineCells(point.path ?? [])) add(c);
      break;
    case 'all':
      for (let y = 0; y < grid.height; y++) for (let x = 0; x < grid.width; x++) add({ x, y });
      break;
  }
  return cells;
}

/**
 * Compiles ley points to a per-cell lookup with the overlap rules (L3): power is the highest there; the strongest point
 * per aspect counts; of two opposed aspects the stronger stays (a tie: the one listed first); other aspects all stay.
 */
export function compileLeyField(points: readonly LeyPointSpec[], grid: BattleGrid, aspects: AspectTable = DEFAULT_ASPECTS): LeyField {
  const opposite = new Map<string, string>();
  for (const [a, b] of aspects.opposed) {
    opposite.set(a, b);
    opposite.set(b, a);
  }
  const byCell = new Map<string, { cell: Cell; here: { point: LeyPointSpec; index: number }[] }>();
  points.forEach((point, index) => {
    for (const cell of leyPointCells(point, grid)) {
      const entry = byCell.get(key(cell)) ?? { cell, here: [] };
      entry.here.push({ point, index });
      byCell.set(key(cell), entry);
    }
  });

  const field = new Map<string, LeyCell>();
  for (const [k, { here }] of byCell) {
    const found: { name: string; power: number; index: number }[] = [];
    for (const { point, index } of here) {
      if (!point.aspect) continue;
      const at = found.findIndex(a => a.name === point.aspect);
      if (at < 0) found.push({ name: point.aspect, power: point.power, index });
      else if (point.power > found[at].power) found[at] = { name: point.aspect, power: point.power, index };
    }
    const kept = found
      .filter(a => !found.some(o => o.name === opposite.get(a.name) && (o.power > a.power || (o.power === a.power && o.index < a.index))))
      .map(a => ({ name: a.name, power: a.power }));
    field.set(k, { power: Math.max(...here.map(h => h.point.power)), aspects: kept, points: here.map(h => h.point) });
  }
  return field;
}
