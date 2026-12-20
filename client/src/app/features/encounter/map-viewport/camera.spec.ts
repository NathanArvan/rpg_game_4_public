import {
  CELL_PX, KEEP_VISIBLE_PX, MAX_ZOOM, MIN_ZOOM, boardSize, clampPan, clampZoom, fitCamera, frameTarget, isCellInView,
  lerpCamera, startCamera, zoomAround,
} from './camera';

describe('camera maths (SPRINT_3M M3, M4)', () => {
  const view = { width: 600, height: 400 };

  it('keeps the zoom between 0.4× and 2×', () => {
    expect(clampZoom(0.1)).toBe(MIN_ZOOM);
    expect(clampZoom(5)).toBe(MAX_ZOOM);
    expect(clampZoom(1.3)).toBe(1.3);
  });

  it('zooms around a screen point, keeping the board point under it where it is', () => {
    const cam = zoomAround({ x: -100, y: -50, zoom: 1 }, 2, 300, 200);
    // Board point under (300, 200) was (400, 250); at zoom 2 it still shows at (300, 200).
    expect(cam).toEqual({ x: 300 - 400 * 2, y: 200 - 250 * 2, zoom: 2 });
  });

  it('clamps the zoom when zooming around a point', () => {
    expect(zoomAround({ x: 0, y: 0, zoom: 1 }, 10, 0, 0).zoom).toBe(MAX_ZOOM);
  });

  it("can't drag the board fully off screen", () => {
    const board = boardSize(48, 32);
    const far = clampPan({ x: 10_000, y: -10_000, zoom: 1 }, board, view);
    expect(far.x).toBe(view.width - KEEP_VISIBLE_PX);                  // its left edge stops short of the right side
    expect(far.y).toBe(KEEP_VISIBLE_PX - board.height);                 // its bottom edge stops short of the top
    expect(clampPan({ x: -20, y: -20, zoom: 1 }, board, view)).toEqual({ x: -20, y: -20, zoom: 1 }); // in range: untouched
  });

  it('fits the whole map, centred', () => {
    const cam = fitCamera(boardSize(20, 20), view);                     // 640 px square into 600×400
    expect(cam.zoom).toBeCloseTo(400 / 640);
    expect(cam.y).toBeCloseTo(0);
    expect(cam.x).toBeCloseTo((600 - 400) / 2);
  });

  it('frames a 20×20 map whole at the start, and centres on the party at zoom 1 on a map too big to fit', () => {
    expect(startCamera(boardSize(20, 20), view, [{ x: 0, y: 0 }])).toEqual(fitCamera(boardSize(20, 20), view));

    const cam = startCamera(boardSize(48, 32), view, [{ x: 3, y: 3 }, { x: 5, y: 5 }]);
    expect(cam.zoom).toBe(1);
    // The party's middle, cell (4, 4)'s centre at 144 px, would sit at the viewport's middle; clamping keeps the
    // board's top-left corner from coming further in than that.
    expect(cam.x).toBe(view.width / 2 - 4.5 * CELL_PX);
    expect(cam.y).toBe(view.height / 2 - 4.5 * CELL_PX);
  });

  it('knows whether a cell is in view, or in its inner part', () => {
    const cam = { x: 0, y: 0, zoom: 1 };
    expect(isCellInView(cam, { x: 0, y: 0 }, view)).toBeTrue();
    expect(isCellInView(cam, { x: 0, y: 0 }, view, 0.8)).toBeFalse();   // 16 px from the edge: outside the inner 80%
    expect(isCellInView(cam, { x: 30, y: 0 }, view)).toBeFalse();
  });

  it("follows cells that leave the viewport's inner 80%, and stays put when they're all in view", () => {
    const board = boardSize(48, 32);
    const cam = { x: 0, y: 0, zoom: 1 };
    expect(frameTarget(cam, [{ x: 9, y: 6 }], board, view)).toBeNull();

    const target = frameTarget(cam, [{ x: 40, y: 20 }], board, view)!;
    expect(target.zoom).toBe(1);
    expect(isCellInView(target, { x: 40, y: 20 }, view, 0.8)).toBeTrue();
    expect(frameTarget(cam, [], board, view)).toBeNull();
  });

  it('frames cells too far apart to fit by zooming out just enough, and no further than MIN_ZOOM', () => {
    const board = boardSize(48, 32);
    const cam = { x: 0, y: 0, zoom: 1 };
    // 600×400 view, inner 80% = 480×320: 30 cells wide (960 px) needs zoom 0.5.
    const walk = [{ x: 5, y: 5 }, { x: 34, y: 8 }];
    const target = frameTarget(cam, walk, board, view)!;
    expect(target.zoom).toBeCloseTo(0.5, 5);
    for (const cell of walk) expect(isCellInView(target, cell, view, 0.8)).toBeTrue();

    const huge = frameTarget(cam, [{ x: 0, y: 0 }, { x: 47, y: 31 }], board, { width: 200, height: 150 })!;
    expect(huge.zoom).toBe(MIN_ZOOM);
  });

  it('pans without zooming in, unless allowed back up to a zoom (the one the round started at)', () => {
    const board = boardSize(48, 32);
    const zoomedOut = { x: 0, y: 0, zoom: 0.5 };
    const near = [{ x: 44, y: 28 }, { x: 46, y: 29 }];
    expect(frameTarget(zoomedOut, near, board, view)!.zoom).toBe(0.5);
    expect(frameTarget(zoomedOut, near, board, view, 1)!.zoom).toBe(1);
  });

  it('eases between two cameras and lands exactly on the target', () => {
    const from = { x: 0, y: 0, zoom: 1 };
    const to = { x: 100, y: -50, zoom: 1 };
    expect(lerpCamera(from, to, 0)).toEqual(from);
    expect(lerpCamera(from, to, 1)).toEqual(to);
    expect(lerpCamera(from, to, 0.5).x).toBeGreaterThan(50);            // ease-out: more than halfway at half time
  });
});
