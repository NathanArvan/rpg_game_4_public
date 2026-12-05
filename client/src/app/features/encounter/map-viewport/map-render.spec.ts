import { DEFAULT_PALETTE, drawMap, readPalette, visibleCells } from './map-render';

describe('map render (SPRINT_3M M2)', () => {
  const view = { width: 320, height: 160 };
  const map = { width: 48, height: 32 };

  it('works out the cells the camera shows, clipped to the map', () => {
    expect(visibleCells({ x: 0, y: 0, zoom: 1 }, view, map)).toEqual({ x0: 0, y0: 0, x1: 10, y1: 5 });
    // Panned 2.5 cells in and zoomed to 2×: 64 px cells.
    expect(visibleCells({ x: -160, y: -64, zoom: 2 }, view, map)).toEqual({ x0: 2, y0: 1, x1: 7, y1: 3 });
    // Off the map's right edge: nothing to draw.
    const off = visibleCells({ x: -48 * 32 - 10, y: 0, zoom: 1 }, view, map);
    expect(off.x1).toBeLessThan(off.x0);
  });

  it('reads the palette from CSS custom properties, falling back to the defaults', () => {
    const style = { getPropertyValue: (name: string) => (name === '--map-floor' ? ' #123456 ' : '') };
    expect(readPalette(style)).toEqual({ ...DEFAULT_PALETTE, floor: '#123456' });
  });

  it('draws the floor for the visible part only, and the grid lines over it', () => {
    const calls: string[] = [];
    const ctx = jasmine.createSpyObj<CanvasRenderingContext2D>('ctx',
      ['setTransform', 'clearRect', 'fillRect', 'beginPath', 'moveTo', 'lineTo', 'stroke', 'strokeRect']);
    ctx.fillRect.and.callFake(((x: number, y: number, w: number, h: number) => { calls.push(`fill ${x},${y} ${w}x${h}`); }) as never);

    drawMap(ctx, { width: 5, height: 5 }, { x: 10, y: 10, zoom: 1 }, view, DEFAULT_PALETTE, 2);

    expect(ctx.setTransform as jasmine.Spy).toHaveBeenCalledWith(2, 0, 0, 2, 0, 0);    // sharp on a high-DPI screen
    expect(ctx.clearRect).toHaveBeenCalledWith(0, 0, 320, 160);
    expect(calls).toEqual(['fill 10,10 160x160']);                     // 5×5 cells of 32 px; rows 0–4 fit (y up to 170 > 160)
    expect(ctx.moveTo).toHaveBeenCalledTimes(6 + 6);                    // 6 vertical + 6 horizontal lines
    expect(ctx.strokeRect).toHaveBeenCalledTimes(1);                    // the map's edge
  });
});
