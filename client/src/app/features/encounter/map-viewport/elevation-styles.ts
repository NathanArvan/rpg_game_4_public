import { Camera } from './camera';
import type { MapLayers, MapPalette } from './map-render';

/**
 * How heights are drawn (3M PR 6, ELEVATION.md §7), one style per UX variant of the `elevation` area
 * (`core/ux/ux-areas.ts`; the ids must match, `ux-areas.spec.ts` checks). `drawMap` calls a style's `shade` over the
 * terrain fills (before grid lines, ley glow and walls) and its `edges` after the walls. Only called on maps with
 * heights.
 */
export interface ElevationStyle {
  shade(ctx: CanvasRenderingContext2D, map: MapLayers, cam: Camera, range: CellRange, size: number, palette: MapPalette): void;
  edges(ctx: CanvasRenderingContext2D, map: MapLayers, cam: Camera, range: CellRange, size: number, palette: MapPalette): void;
}

export interface CellRange { x0: number; y0: number; x1: number; y1: number }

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

export const heightOf = (map: MapLayers, x: number, y: number) => map.heights?.[y]?.[x] ?? 0;

/** The edges with a height difference among the visible cells (each once: its east and south sides), slopes and cliffs. */
export function visibleHeightEdges(map: MapLayers, range: CellRange): HeightEdge[] {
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

/** Heights (3M PR 6): each cell above 0 a step lighter per level, over its floor or terrain fill. */
function shadeLevels(ctx: CanvasRenderingContext2D, map: MapLayers, cam: Camera, range: CellRange, size: number): void {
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
function drawEdges(
  ctx: CanvasRenderingContext2D, map: MapLayers, cam: Camera, range: CellRange,
  size: number, palette: MapPalette,
): void {
  const edges = visibleHeightEdges(map, range);
  if (edges.length === 0) return;
  drawCliffs(ctx, edges, cam, size, palette);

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

/** Cliff edges only: a thick dark line along every edge two or more levels high. */
function drawCliffs(ctx: CanvasRenderingContext2D, edges: HeightEdge[], cam: Camera, size: number, palette: MapPalette): void {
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
}

export const ELEVATION_STYLES: Readonly<Record<string, ElevationStyle>> = {
  chevrons: { shade: shadeLevels, edges: drawEdges },
  plain: {
    shade: shadeLevels,
    edges: (ctx, map, cam, range, size, palette) => drawCliffs(ctx, visibleHeightEdges(map, range), cam, size, palette),
  },
};

export const DEFAULT_ELEVATION_STYLE = 'chevrons';

/** The style for an id; unknown or absent: the default. */
export function elevationStyle(id: string | undefined): ElevationStyle {
  return ELEVATION_STYLES[id ?? DEFAULT_ELEVATION_STYLE] ?? ELEVATION_STYLES[DEFAULT_ELEVATION_STYLE];
}
