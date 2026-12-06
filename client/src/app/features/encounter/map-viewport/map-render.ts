import { Camera, CELL_PX, Size } from './camera';
import { LeyCell, LeyField, LeyPointSpec, lineCells } from '../../../rules/ley-field';
import { TerrainInfo, describeTerrain } from '../../../rules/pathfinder';

/**
 * Draws the map's background layer (SPRINT_3M M2) on a canvas the size of the viewport, for the part of the map the
 * camera shows. Pure functions over a 2D context: the viewport calls `drawMap` when the camera, the viewport's size or
 * the map changes, never for planning clicks or playback beats.
 *
 * PR 1 draws the floor and grid lines; PR 2 the walls; PR 4 the ley points (a glow per cell, coloured by aspect, brighter
 * with power; line-shaped ones as a band along their cells; two aspects in a cell striped); PR 5 the terrain types (a
 * fill and a pattern per type: water ripples, rough dots, thicket hatching, a dark chasm); PR 6 the heights (each level
 * a step lighter, a thick dark line along cliff edges, chevrons pointing uphill on slope edges, and an optional overlay
 * of each cell's level). 3C PR 1: fog of war, a dark wash over every cell the viewer doesn't see (terrain and ley glow
 * stay readable underneath).
 */

export interface MapLayers {
  width: number;
  height: number;
  /** Terrain rows, top first ('#' = wall, 3M.2); empty or absent for a blank map. */
  terrain?: readonly string[];
  /** The ley points compiled per cell (3M.5); absent or empty for none. */
  ley?: LeyField;
  /** The ley points as authored, for the bands along line-shaped ones. */
  leyPoints?: readonly LeyPointSpec[];
  /** Height of each cell by row (3M PR 6); absent or null for a flat map. */
  heights?: readonly (readonly number[])[] | null;
  /** Print each cell's height level on it (the viewport's Heights toggle, 3M PR 6). */
  showHeights?: boolean;
  /**
   * The cells the viewer sees (3C, `cellKey`s); every other cell is fogged. Absent or null: no fog (fog of war off, or the
   * GM's full view).
   */
  lit?: ReadonlySet<string> | null;
}

/** How dark a fogged cell is drawn (3C PR 1): dark enough to read as "out of sight", light enough to see the terrain. */
export const FOG_COLOR = 'rgba(20, 24, 38, 0.55)';

/** The legend row for fogged cells (3C PR 1), shown when fog of war is on. */
export const FOG_LEGEND_ENTRY: LegendEntry = { code: 'fog', fill: FOG_COLOR, ink: '#141826', text: 'Fogged — out of sight' };

/** The visible cells that are fogged (3C PR 1): in the camera's range and not lit. None without fog. */
export function visibleFog(map: MapLayers, range: { x0: number; y0: number; x1: number; y1: number }): { x: number; y: number }[] {
  const cells: { x: number; y: number }[] = [];
  if (!map.lit) return cells;
  for (let y = range.y0; y <= range.y1; y++)
    for (let x = range.x0; x <= range.x1; x++)
      if (!map.lit.has(`${x},${y}`)) cells.push({ x, y });
  return cells;
}

/** How much lighter a cell of this height is drawn (3M PR 6, ELEVATION.md §7): a white wash, a step per level. */
export function heightShade(level: number): number {
  return Math.min(0.6, Math.max(0, level) * 0.14);
}

/** An edge between two neighbouring cells at different heights (3M PR 6), as drawn. */
export interface HeightEdge {
  /** The cell on the west or north side of the edge. */
  x: number;
  y: number;
  /** 'e': between (x, y) and (x + 1, y); 's': between (x, y) and (x, y + 1). */
  side: 'e' | 's';
  kind: 'slope' | 'cliff';
  /** For a slope, which way is up: +1 toward the east / south neighbour, −1 toward (x, y). */
  up: 1 | -1;
}

const heightOf = (map: MapLayers, x: number, y: number) => map.heights?.[y]?.[x] ?? 0;

/** The edges with a height difference among the visible cells (each once: its east and south sides), slopes and cliffs. */
export function visibleHeightEdges(map: MapLayers, range: { x0: number; y0: number; x1: number; y1: number }): HeightEdge[] {
  const edges: HeightEdge[] = [];
  if (!map.heights?.length) return edges;
  for (let y = Math.max(0, range.y0 - 1); y <= range.y1; y++)
    for (let x = Math.max(0, range.x0 - 1); x <= range.x1; x++) {
      const h = heightOf(map, x, y);
      for (const [side, nx, ny] of [['e', x + 1, y], ['s', x, y + 1]] as const) {
        if (nx >= map.width || ny >= map.height) continue;
        const d = heightOf(map, nx, ny) - h;
        if (d === 0) continue;
        edges.push({ x, y, side, kind: Math.abs(d) >= 2 ? 'cliff' : 'slope', up: d > 0 ? 1 : -1 });
      }
    }
  return edges;
}

/**
 * How each terrain code is drawn (3M PR 5): a fill and a pattern. Looks only: costs and flags come from the server's
 * table (`MapDto.terrainTypes`). A code with no style here is drawn in the fallback grey.
 */
export interface TerrainStyle {
  fill: string;
  /** Colour of the pattern drawn over the fill. */
  ink: string;
  pattern: 'ripples' | 'dots' | 'hatch' | 'void' | 'none';
}

export const TERRAIN_STYLES: Readonly<Record<string, TerrainStyle>> = {
  ',': { fill: '#d6c69a', ink: '#9c8a5c', pattern: 'dots' },
  '~': { fill: '#a9d6ea', ink: '#5fa3c4', pattern: 'ripples' },
  '=': { fill: '#3f7fae', ink: '#a9d6ea', pattern: 'ripples' },
  'T': { fill: '#7fa85e', ink: '#3f6a2a', pattern: 'hatch' },
  'x': { fill: '#2b2420', ink: '#000000', pattern: 'void' },
};

export const FALLBACK_TERRAIN_STYLE: TerrainStyle = { fill: '#bdbdbd', ink: '#757575', pattern: 'none' };

/** How a terrain code is drawn. */
export function terrainStyle(code: string): TerrainStyle {
  return TERRAIN_STYLES[code] ?? FALLBACK_TERRAIN_STYLE;
}

/** One row of the terrain legend (3M PR 5). */
export interface LegendEntry {
  code: string;
  fill: string;
  ink: string;
  /** "Shallow water — costs 2". */
  text: string;
}

/**
 * The legend for a map (3M PR 5): every terrain type its rows use other than floor, in the server table's order, with
 * its swatch and what it costs or blocks. Empty for an all-floor map.
 */
export function terrainLegend(terrain: readonly string[], types: readonly TerrainInfo[]): LegendEntry[] {
  const used = new Set(terrain.join(''));
  return types
    .filter(t => t.code !== '.' && used.has(t.code))
    .map(t => {
      const style = t.code === '#' ? { fill: DEFAULT_PALETTE.wall, ink: DEFAULT_PALETTE.wallEdge } : terrainStyle(t.code);
      const text = t.code === '#' ? 'Wall — blocks movement and sight' : describeTerrain(t) ?? t.name;
      return { code: t.code, fill: style.fill, ink: style.ink, text };
    });
}

/** Glow colour per aspect (3M.5); raw ley energy is a pale gold. */
export const ASPECT_COLORS: Readonly<Record<string, string>> = {
  raw: '#fff3b0', flame: '#ff7043', water: '#42a5f5', stone: '#8d6e63', wind: '#b2ebf2', metal: '#90a4ae', wood: '#7cb342',
  holy: '#fff176', unholy: '#7e57c2', death: '#546e7a', life: '#66bb6a', order: '#5c6bc0', chaos: '#ec407a',
};

/** The colours a ley cell glows in: one per aspect there, or the raw colour. */
export function leyColors(cell: LeyCell): string[] {
  return cell.aspects.length > 0 ? cell.aspects.map(a => ASPECT_COLORS[a.name] ?? ASPECT_COLORS['raw']) : [ASPECT_COLORS['raw']];
}

/** How strongly a cell of this power glows (0–1): power 1 is faint, power 3 strong. */
export function leyAlpha(power: number): number {
  return Math.min(0.75, 0.2 + 0.18 * power);
}

/** Colours, read from the viewport's CSS custom properties so the canvas follows the app's palette. */
export interface MapPalette {
  floor: string;
  line: string;
  edge: string;
  wall: string;
  wallEdge: string;
}

export const DEFAULT_PALETTE: MapPalette = {
  floor: '#e8dfc8', line: '#b9ad8f', edge: '#555555', wall: '#6d5f4b', wallEdge: '#3e3428',
};

/** Reads the palette from `--map-floor`, `--map-line`, `--map-edge`, `--map-wall` and `--map-wall-edge`, falling back to the defaults. */
export function readPalette(style: Pick<CSSStyleDeclaration, 'getPropertyValue'>): MapPalette {
  const read = (name: string, fallback: string) => style.getPropertyValue(name).trim() || fallback;
  return {
    floor: read('--map-floor', DEFAULT_PALETTE.floor),
    line: read('--map-line', DEFAULT_PALETTE.line),
    edge: read('--map-edge', DEFAULT_PALETTE.edge),
    wall: read('--map-wall', DEFAULT_PALETTE.wall),
    wallEdge: read('--map-wall-edge', DEFAULT_PALETTE.wallEdge),
  };
}

/** The cells the camera shows (inclusive), clipped to the map; empty (x1 < x0) when none are. */
export function visibleCells(cam: Camera, view: Size, map: MapLayers, cellPx = CELL_PX): { x0: number; y0: number; x1: number; y1: number } {
  const size = cellPx * cam.zoom;
  return {
    x0: Math.max(0, Math.floor(-cam.x / size)),
    y0: Math.max(0, Math.floor(-cam.y / size)),
    x1: Math.min(map.width - 1, Math.floor((view.width - cam.x) / size)),
    y1: Math.min(map.height - 1, Math.floor((view.height - cam.y) / size)),
  };
}

/**
 * Draws the visible part of the map. The context's transform is reset to `pixelRatio` (device pixels per CSS pixel)
 * so drawing stays sharp at every zoom.
 */
export function drawMap(
  ctx: CanvasRenderingContext2D, map: MapLayers, cam: Camera, view: Size, palette: MapPalette = DEFAULT_PALETTE,
  pixelRatio = 1, cellPx = CELL_PX,
): void {
  ctx.setTransform(pixelRatio, 0, 0, pixelRatio, 0, 0);
  ctx.clearRect(0, 0, view.width, view.height);
  const size = cellPx * cam.zoom;
  const range = visibleCells(cam, view, map, cellPx);
  if (range.x1 < range.x0 || range.y1 < range.y0) return;

  // Floor: one rectangle for the visible part of the map.
  const left = cam.x + range.x0 * size;
  const top = cam.y + range.y0 * size;
  const right = cam.x + (range.x1 + 1) * size;
  const bottom = cam.y + (range.y1 + 1) * size;
  ctx.fillStyle = palette.floor;
  ctx.fillRect(left, top, right - left, bottom - top);

  drawTerrain(ctx, map, cam, range, size);
  drawHeightShading(ctx, map, cam, range, size);

  // Grid lines between cells, snapped to half pixels so 1px lines stay crisp.
  ctx.strokeStyle = palette.line;
  ctx.lineWidth = 1;
  ctx.beginPath();
  for (let x = range.x0; x <= range.x1 + 1; x++) {
    const sx = Math.round(cam.x + x * size) + 0.5;
    ctx.moveTo(sx, top);
    ctx.lineTo(sx, bottom);
  }
  for (let y = range.y0; y <= range.y1 + 1; y++) {
    const sy = Math.round(cam.y + y * size) + 0.5;
    ctx.moveTo(left, sy);
    ctx.lineTo(right, sy);
  }
  ctx.stroke();

  drawLey(ctx, map, cam, range, size);
  drawWalls(ctx, map, cam, range, size, palette);
  drawHeightEdges(ctx, map, cam, range, size, palette);
  if (map.showHeights) drawHeightNumbers(ctx, map, cam, range, size, palette);
  drawFog(ctx, map, cam, range, size);

  // The map's edge.
  ctx.strokeStyle = palette.edge;
  ctx.lineWidth = 2;
  ctx.strokeRect(cam.x - 1, cam.y - 1, map.width * size + 2, map.height * size + 2);
}

/** Fog of war (3C PR 1): a dark wash over each visible cell the viewer doesn't see. */
function drawFog(
  ctx: CanvasRenderingContext2D, map: MapLayers, cam: Camera, range: { x0: number; y0: number; x1: number; y1: number }, size: number,
): void {
  const cells = visibleFog(map, range);
  if (cells.length === 0) return;
  ctx.fillStyle = FOG_COLOR;
  for (const { x, y } of cells) ctx.fillRect(cam.x + x * size, cam.y + y * size, size, size);
}

/** The visible ley cells (3M.5), in visible-range order. */
export function visibleLeyCells(map: MapLayers, range: { x0: number; y0: number; x1: number; y1: number }): { x: number; y: number; cell: LeyCell }[] {
  const cells: { x: number; y: number; cell: LeyCell }[] = [];
  if (!map.ley || map.ley.size === 0) return cells;
  for (let y = range.y0; y <= range.y1; y++)
    for (let x = range.x0; x <= range.x1; x++) {
      const cell = map.ley.get(`${x},${y}`);
      if (cell) cells.push({ x, y, cell });
    }
  return cells;
}

/**
 * Ley points (3M.5, LEY_LINES.md §8): each ley cell glows in its aspect's colour (pale gold for raw energy), brighter with
 * power; a cell with two aspects is striped; a line-shaped ley point gets a band through its cells' centres.
 */
function drawLey(
  ctx: CanvasRenderingContext2D, map: MapLayers, cam: Camera, range: { x0: number; y0: number; x1: number; y1: number }, size: number,
): void {
  const cells = visibleLeyCells(map, range);
  if (cells.length === 0) return;
  for (const { x, y, cell } of cells) {
    const colors = leyColors(cell);
    const left = cam.x + x * size, top = cam.y + y * size;
    ctx.globalAlpha = leyAlpha(cell.power);
    const stripe = size / colors.length;
    colors.forEach((color, i) => {
      ctx.fillStyle = color;
      ctx.fillRect(left + i * stripe, top, stripe, size);
    });
  }
  ctx.globalAlpha = 1;

  // Bands along line-shaped ley points: a thick translucent stroke through their cells' centres.
  for (const point of map.leyPoints ?? []) {
    if (point.shape !== 'line' || !point.path?.length) continue;
    const path = lineCells(point.path);
    ctx.strokeStyle = ASPECT_COLORS[point.aspect ?? 'raw'] ?? ASPECT_COLORS['raw'];
    ctx.globalAlpha = 0.55;
    ctx.lineWidth = Math.max(2, size / 4);
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';
    ctx.beginPath();
    path.forEach((c, i) => {
      const sx = cam.x + (c.x + 0.5) * size, sy = cam.y + (c.y + 0.5) * size;
      if (i === 0) ctx.moveTo(sx, sy); else ctx.lineTo(sx, sy);
    });
    ctx.stroke();
  }
  ctx.globalAlpha = 1;
}

/** The visible terrain cells other than floor and wall (3M PR 5), in visible-range order. */
export function visibleTerrain(map: MapLayers, range: { x0: number; y0: number; x1: number; y1: number }): { x: number; y: number; code: string }[] {
  const cells: { x: number; y: number; code: string }[] = [];
  const rows = map.terrain ?? [];
  for (let y = range.y0; y <= range.y1; y++) {
    const row = rows[y];
    if (!row) continue;
    for (let x = range.x0; x <= range.x1; x++) {
      const code = row[x];
      if (code && code !== '.' && code !== '#') cells.push({ x, y, code });
    }
  }
  return cells;
}

/** Terrain types (3M PR 5): each cell's fill, then its pattern. Drawn under the grid lines, ley glow and walls. */
function drawTerrain(
  ctx: CanvasRenderingContext2D, map: MapLayers, cam: Camera, range: { x0: number; y0: number; x1: number; y1: number }, size: number,
): void {
  const cells = visibleTerrain(map, range);
  if (cells.length === 0) return;
  for (const { x, y, code } of cells) {
    ctx.fillStyle = terrainStyle(code).fill;
    ctx.fillRect(cam.x + x * size, cam.y + y * size, size, size);
  }
  const unit = size / 8;
  ctx.lineWidth = Math.max(1, size / 24);
  for (const { x, y, code } of cells) {
    const style = terrainStyle(code);
    const left = cam.x + x * size, top = cam.y + y * size;
    ctx.strokeStyle = style.ink;
    ctx.fillStyle = style.ink;
    switch (style.pattern) {
      case 'ripples':
        ctx.beginPath();
        for (const row of [2.5, 5.5]) {
          const sy = top + row * unit;
          ctx.moveTo(left + unit, sy);
          ctx.quadraticCurveTo(left + 2.5 * unit, sy - unit, left + 4 * unit, sy);
          ctx.quadraticCurveTo(left + 5.5 * unit, sy + unit, left + 7 * unit, sy);
        }
        ctx.stroke();
        break;
      case 'dots':
        for (const [dx, dy] of [[2, 2], [6, 3], [3, 6], [6.5, 6.5], [4.5, 4.5]]) {
          ctx.fillRect(left + dx * unit - unit / 3, top + dy * unit - unit / 3, unit * 0.66, unit * 0.66);
        }
        break;
      case 'hatch':
        ctx.beginPath();
        for (let i = 1; i < 8; i += 2) {
          ctx.moveTo(left + i * unit, top + size);
          ctx.lineTo(left + size, top + i * unit);
          ctx.moveTo(left, top + i * unit);
          ctx.lineTo(left + i * unit, top);
        }
        ctx.stroke();
        break;
      case 'void':
        ctx.globalAlpha = 0.5;
        ctx.fillRect(left + unit, top + unit, size - 2 * unit, size - 2 * unit);
        ctx.globalAlpha = 1;
        break;
    }
  }
}

/** The visible wall cells (3M.2), in visible-range order. */
export function visibleWalls(map: MapLayers, range: { x0: number; y0: number; x1: number; y1: number }): { x: number; y: number }[] {
  const walls: { x: number; y: number }[] = [];
  const rows = map.terrain ?? [];
  for (let y = range.y0; y <= range.y1; y++) {
    const row = rows[y];
    if (!row) continue;
    for (let x = range.x0; x <= range.x1; x++) if (row[x] === '#') walls.push({ x, y });
  }
  return walls;
}

/**
 * Walls fill their whole cell (SPRINT_3M M5): a solid block, with a darker outline only where a wall meets a floor
 * cell, so a run of walls reads as one structure.
 */
function drawWalls(
  ctx: CanvasRenderingContext2D, map: MapLayers, cam: Camera, range: { x0: number; y0: number; x1: number; y1: number },
  size: number, palette: MapPalette,
): void {
  const walls = visibleWalls(map, range);
  if (walls.length === 0) return;
  const rows = map.terrain ?? [];
  const isWall = (x: number, y: number) => rows[y]?.[x] === '#';
  ctx.fillStyle = palette.wall;
  for (const { x, y } of walls) ctx.fillRect(cam.x + x * size, cam.y + y * size, size, size);

  ctx.strokeStyle = palette.wallEdge;
  ctx.lineWidth = Math.max(1, size / 16);
  ctx.beginPath();
  for (const { x, y } of walls) {
    const left = cam.x + x * size, top = cam.y + y * size;
    if (!isWall(x, y - 1)) { ctx.moveTo(left, top); ctx.lineTo(left + size, top); }
    if (!isWall(x, y + 1)) { ctx.moveTo(left, top + size); ctx.lineTo(left + size, top + size); }
    if (!isWall(x - 1, y)) { ctx.moveTo(left, top); ctx.lineTo(left, top + size); }
    if (!isWall(x + 1, y)) { ctx.moveTo(left + size, top); ctx.lineTo(left + size, top + size); }
  }
  ctx.stroke();
}

/** Heights (3M PR 6): each cell above 0 a step lighter per level, over its floor or terrain fill. */
function drawHeightShading(
  ctx: CanvasRenderingContext2D, map: MapLayers, cam: Camera, range: { x0: number; y0: number; x1: number; y1: number }, size: number,
): void {
  if (!map.heights?.length) return;
  ctx.fillStyle = '#ffffff';
  for (let y = range.y0; y <= range.y1; y++)
    for (let x = range.x0; x <= range.x1; x++) {
      const alpha = heightShade(heightOf(map, x, y));
      if (alpha === 0) continue;
      ctx.globalAlpha = alpha;
      ctx.fillRect(cam.x + x * size, cam.y + y * size, size, size);
    }
  ctx.globalAlpha = 1;
}

/**
 * Height edges (3M PR 6, ELEVATION.md §7): a thick dark line along every cliff edge (where you can't go or melee), and on
 * slope edges two small chevrons pointing uphill.
 */
function drawHeightEdges(
  ctx: CanvasRenderingContext2D, map: MapLayers, cam: Camera, range: { x0: number; y0: number; x1: number; y1: number },
  size: number, palette: MapPalette,
): void {
  const edges = visibleHeightEdges(map, range);
  if (edges.length === 0) return;
  ctx.lineCap = 'round';
  ctx.strokeStyle = palette.wallEdge;
  ctx.lineWidth = Math.max(2, size / 8);
  ctx.beginPath();
  for (const e of edges.filter(e => e.kind === 'cliff')) {
    const left = cam.x + (e.x + 1) * size, top = cam.y + (e.y + 1) * size;
    if (e.side === 'e') { ctx.moveTo(left, cam.y + e.y * size); ctx.lineTo(left, top); }
    else { ctx.moveTo(cam.x + e.x * size, top); ctx.lineTo(left, top); }
  }
  ctx.stroke();

  ctx.strokeStyle = palette.edge;
  ctx.lineWidth = Math.max(1, size / 20);
  const c = size / 9; // chevron half-width
  ctx.beginPath();
  for (const e of edges.filter(e => e.kind === 'slope')) {
    for (const t of [0.3, 0.7]) {
      if (e.side === 'e') {
        const sx = cam.x + (e.x + 1) * size, sy = cam.y + (e.y + t) * size;
        // Points toward the higher side: east when up = 1.
        ctx.moveTo(sx - e.up * c, sy - c); ctx.lineTo(sx + e.up * c, sy); ctx.lineTo(sx - e.up * c, sy + c);
      } else {
        const sx = cam.x + (e.x + t) * size, sy = cam.y + (e.y + 1) * size;
        ctx.moveTo(sx - c, sy - e.up * c); ctx.lineTo(sx, sy + e.up * c); ctx.lineTo(sx + c, sy - e.up * c);
      }
    }
  }
  ctx.stroke();
}

/** The Heights overlay (3M PR 6): each visible cell's level in its top-left corner, where tokens don't cover it. */
function drawHeightNumbers(
  ctx: CanvasRenderingContext2D, map: MapLayers, cam: Camera, range: { x0: number; y0: number; x1: number; y1: number },
  size: number, palette: MapPalette,
): void {
  if (size < 14) return; // too small to read
  ctx.fillStyle = palette.edge;
  ctx.font = `${Math.round(size / 3.2)}px sans-serif`;
  ctx.textAlign = 'left';
  ctx.textBaseline = 'top';
  for (let y = range.y0; y <= range.y1; y++)
    for (let x = range.x0; x <= range.x1; x++) {
      if (map.terrain?.[y]?.[x] === '#') continue;
      ctx.fillText(String(heightOf(map, x, y)), cam.x + x * size + 2, cam.y + y * size + 1);
    }
}
