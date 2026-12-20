import { Position } from '../../../state/map/map.state.model';

/**
 * Camera maths for the map viewport (SPRINT_3M M3, M4). Pure: no DOM, no Angular.
 *
 * The camera places the board inside the viewport: a board point (px, py) at zoom 1 shows at
 * screen (x + px * zoom, y + py * zoom), relative to the viewport's top-left corner.
 */
export interface Camera {
  x: number;
  y: number;
  zoom: number;
}

export interface Size {
  width: number;
  height: number;
}

/** Board pixels per cell at zoom 1 (SPRINT_3M M2). */
export const CELL_PX = 32;
export const MIN_ZOOM = 0.4;
export const MAX_ZOOM = 2;
/** A press that moves less than this is a click, not a drag (M3). */
export const DRAG_THRESHOLD_PX = 5;
/** The start of an encounter fits the whole map only if cells stay at least about this big (M3). */
export const MIN_FIT_CELL_PX = 19;
/** How far the board may be dragged off screen: at least this much of it (or all of a smaller one) stays in view. */
export const KEEP_VISIBLE_PX = 96;
/** Follow keeps the cells a beat involves inside this share of the viewport (M4). */
export const FOLLOW_INNER = 0.8;

export function clampZoom(zoom: number): number {
  return Math.min(MAX_ZOOM, Math.max(MIN_ZOOM, zoom));
}

/** The board's size in pixels at zoom 1. */
export function boardSize(gridWidth: number, gridHeight: number, cellPx = CELL_PX): Size {
  return { width: gridWidth * cellPx, height: gridHeight * cellPx };
}

/** Keeps part of the board in view: it can't be dragged fully off screen. */
export function clampPan(cam: Camera, board: Size, view: Size): Camera {
  const clampAxis = (offset: number, boardPx: number, viewPx: number) => {
    const keep = Math.min(KEEP_VISIBLE_PX, boardPx, viewPx);
    return Math.min(viewPx - keep, Math.max(keep - boardPx, offset));
  };
  return {
    zoom: cam.zoom,
    x: clampAxis(cam.x, board.width * cam.zoom, view.width),
    y: clampAxis(cam.y, board.height * cam.zoom, view.height),
  };
}

/** Zooms to `zoom` (clamped) keeping the board point under screen point (sx, sy) where it is. */
export function zoomAround(cam: Camera, zoom: number, sx: number, sy: number): Camera {
  const z = clampZoom(zoom);
  const bx = (sx - cam.x) / cam.zoom;
  const by = (sy - cam.y) / cam.zoom;
  return { zoom: z, x: sx - bx * z, y: sy - by * z };
}

/** The zoom at which the whole board fits the viewport (not clamped). */
export function fitZoom(board: Size, view: Size): number {
  if (board.width <= 0 || board.height <= 0) return 1;
  return Math.min(view.width / board.width, view.height / board.height);
}

/** The whole map in view, centred (Fit). The zoom stays within its range, so a huge map may not fit. */
export function fitCamera(board: Size, view: Size): Camera {
  const zoom = clampZoom(fitZoom(board, view));
  return { zoom, x: (view.width - board.width * zoom) / 2, y: (view.height - board.height * zoom) / 2 };
}

/** The board point (zoom 1) at the centre of a cell. */
export function cellCenter(cell: Position, cellPx = CELL_PX): { x: number; y: number } {
  return { x: (cell.x + 0.5) * cellPx, y: (cell.y + 0.5) * cellPx };
}

/** Puts a board point (zoom 1) at the centre of the viewport, keeping the zoom. */
export function centerOnPoint(cam: Camera, point: { x: number; y: number }, view: Size, zoom = cam.zoom): Camera {
  return { zoom, x: view.width / 2 - point.x * zoom, y: view.height / 2 - point.y * zoom };
}

/** The middle of some cells (their bounding box's centre), as a board point; null for none. */
export function cellsCenter(cells: readonly Position[], cellPx = CELL_PX): { x: number; y: number } | null {
  if (cells.length === 0) return null;
  const xs = cells.map(c => c.x);
  const ys = cells.map(c => c.y);
  return cellCenter({ x: (Math.min(...xs) + Math.max(...xs)) / 2, y: (Math.min(...ys) + Math.max(...ys)) / 2 }, cellPx);
}

/** Whether a cell's centre shows inside the viewport, shrunk to `inner` of its size around the middle. */
export function isCellInView(cam: Camera, cell: Position, view: Size, inner = 1, cellPx = CELL_PX): boolean {
  const p = cellCenter(cell, cellPx);
  const sx = cam.x + p.x * cam.zoom;
  const sy = cam.y + p.y * cam.zoom;
  const mx = (view.width * (1 - inner)) / 2;
  const my = (view.height * (1 - inner)) / 2;
  return sx >= mx && sx <= view.width - mx && sy >= my && sy <= view.height - my;
}

/**
 * The start-of-encounter framing (M3): the whole map if cells stay at least ~20 px, otherwise zoom 1 centred on
 * the party (the middle of `party`), or on the map's middle if there's no party to centre on.
 */
export function startCamera(board: Size, view: Size, party: readonly Position[]): Camera {
  if (fitZoom(board, view) * CELL_PX >= MIN_FIT_CELL_PX) return fitCamera(board, view);
  const target = cellsCenter(party) ?? { x: board.width / 2, y: board.height / 2 };
  return clampPan(centerOnPoint({ x: 0, y: 0, zoom: 1 }, target, view, 1), board, view);
}

/**
 * Framing a tick's movement (and the camera's follow during playback): null when every cell already shows inside the
 * inner 80% of the viewport. Otherwise the camera that centres them, zoomed out just enough that they all fit (never
 * below MIN_ZOOM, so on a huge map some may still be out of view) and never zoomed in past `maxZoom`: the current zoom
 * for plain follow (pan only), the zoom the round started at for framing (so a round that zoomed out can come back in).
 */
export function frameTarget(
  cam: Camera, cells: readonly Position[], board: Size, view: Size, maxZoom = cam.zoom, cellPx = CELL_PX,
): Camera | null {
  if (cells.length === 0 || cells.every(c => isCellInView(cam, c, view, FOLLOW_INNER, cellPx))) return null;
  const xs = cells.map(c => c.x);
  const ys = cells.map(c => c.y);
  // Centres must land in the inner area; a cell more keeps the outer tokens whole.
  const spanX = (Math.max(...xs) - Math.min(...xs) + 1) * cellPx;
  const spanY = (Math.max(...ys) - Math.min(...ys) + 1) * cellPx;
  const fits = Math.min((view.width * FOLLOW_INNER) / spanX, (view.height * FOLLOW_INNER) / spanY);
  const zoom = clampZoom(Math.min(Math.max(maxZoom, MIN_ZOOM), fits));
  return clampPan(centerOnPoint(cam, cellsCenter(cells, cellPx)!, view, zoom), board, view);
}

/** Ease-out (cubic) between two cameras, t from 0 to 1. */
export function lerpCamera(from: Camera, to: Camera, t: number): Camera {
  const e = 1 - Math.pow(1 - Math.min(1, Math.max(0, t)), 3);
  return { x: from.x + (to.x - from.x) * e, y: from.y + (to.y - from.y) * e, zoom: from.zoom + (to.zoom - from.zoom) * e };
}
