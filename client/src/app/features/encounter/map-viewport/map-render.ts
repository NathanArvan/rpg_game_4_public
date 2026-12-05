import { Camera, CELL_PX, Size } from './camera';
import { LeyCell, LeyField, LeyPointSpec, lineCells } from '../../../rules/ley-field';

/**
 * Draws the map's background layer (SPRINT_3M M2) on a canvas the size of the viewport, for the part of the map the
 * camera shows. Pure functions over a 2D context: the viewport calls `drawMap` when the camera, the viewport's size or
 * the map changes, never for planning clicks or playback beats.
 *
 * PR 1 draws the floor and grid lines; PR 2 the walls; PR 4 the ley points (a glow per cell, coloured by aspect, brighter
 * with power; line-shaped ones as a band along their cells; two aspects in a cell striped). Later passes go here: terrain
 * fills (PR 5), height shading and edges (PR 6).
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

  // The map's edge.
  ctx.strokeStyle = palette.edge;
  ctx.lineWidth = 2;
  ctx.strokeRect(cam.x - 1, cam.y - 1, map.width * size + 2, map.height * size + 2);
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
