import {
  ASPECT_COLORS, DEFAULT_PALETTE, FALLBACK_TERRAIN_STYLE, TERRAIN_STYLES, drawMap, leyAlpha, leyColors, readPalette, terrainStyle,
  heightShade, terrainLegend, visibleCells, visibleHeightEdges, visibleLeyCells, visibleTerrain, visibleWalls,
  FOG_COLOR, visibleFog,
} from './map-render';
import { compileLeyField } from '../../../rules/ley-field';
import { blankGrid } from '../../../rules/pathfinder';
import { makeLeyPoint, TERRAIN_TYPES } from '../../../testing/builders';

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

  it('fogs every visible cell the viewer doesn\'t see, last, and nothing without fog (3C PR 1)', () => {
    const lit = new Set(['0,0', '1,0', '0,1']);
    expect(visibleFog({ width: 2, height: 2 }, { x0: 0, y0: 0, x1: 1, y1: 1 })).toEqual([]);
    expect(visibleFog({ width: 2, height: 2, lit }, { x0: 0, y0: 0, x1: 1, y1: 1 })).toEqual([{ x: 1, y: 1 }]);

    const fills: string[] = [];
    const ctx = jasmine.createSpyObj<CanvasRenderingContext2D>('ctx',
      ['setTransform', 'clearRect', 'fillRect', 'beginPath', 'moveTo', 'lineTo', 'stroke', 'strokeRect']);
    ctx.fillRect.and.callFake(((x: number, y: number, w: number, h: number) => { fills.push(`${ctx.fillStyle} ${x},${y} ${w}x${h}`); }) as never);
    drawMap(ctx, { width: 2, height: 2, lit }, { x: 0, y: 0, zoom: 1 }, view);
    expect(fills[fills.length - 1]).toBe(`${FOG_COLOR} 32,32 32x32`);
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

  it('finds the visible ley cells and colours them by aspect, brighter with power (3M.5)', () => {
    const points = [
      makeLeyPoint({ id: 'heart', at: { x: 1, y: 1 }, power: 3 }),
      makeLeyPoint({ id: 'grove', shape: 'area', at: { x: 3, y: 1 }, radius: 1, power: 2, aspect: 'life' }),
      makeLeyPoint({ id: 'stream', shape: 'line', at: null, path: [{ x: 2, y: 2 }, { x: 4, y: 2 }], power: 1, aspect: 'water' }),
    ];
    const ley = compileLeyField(points, blankGrid(5, 3));
    const visible = visibleLeyCells({ width: 5, height: 3, ley }, { x0: 0, y0: 0, x1: 1, y1: 1 });
    expect(visible.map(v => `${v.x},${v.y}`)).toEqual(['1,1']);
    expect(leyColors(ley.get('1,1')!)).toEqual([ASPECT_COLORS['raw']]);
    expect(leyColors(ley.get('3,2')!)).toEqual([ASPECT_COLORS['life'], ASPECT_COLORS['water']]); // striped
    expect(leyAlpha(3)).toBeGreaterThan(leyAlpha(1));
  });

  it('draws ley cells and a band along a line-shaped ley point (3M.5)', () => {
    const ctx = jasmine.createSpyObj<CanvasRenderingContext2D>('ctx',
      ['setTransform', 'clearRect', 'fillRect', 'beginPath', 'moveTo', 'lineTo', 'stroke', 'strokeRect']);
    const fills: string[] = [];
    ctx.fillRect.and.callFake(((x: number, y: number, w: number) => { fills.push(`${x},${y} ${w}`); }) as never);
    const points = [makeLeyPoint({ id: 'stream', shape: 'line', at: null, path: [{ x: 0, y: 0 }, { x: 2, y: 0 }], power: 1, aspect: 'water' })];
    const ley = compileLeyField(points, blankGrid(5, 5));

    drawMap(ctx, { width: 5, height: 5, ley, leyPoints: points }, { x: 0, y: 0, zoom: 1 }, view);

    expect(fills).toEqual(['0,0 160', '0,0 32', '32,0 32', '64,0 32']); // the floor, then the three ley cells
    expect(ctx.stroke).toHaveBeenCalledTimes(2);                       // the grid lines and the stream's band
  });

  it('finds the visible walls (3M.2)', () => {
    const terrain = ['..#..', '.....', '##...'];
    expect(visibleWalls({ width: 5, height: 3, terrain }, { x0: 0, y0: 0, x1: 4, y1: 2 })).toEqual([
      { x: 2, y: 0 }, { x: 0, y: 2 }, { x: 1, y: 2 },
    ]);
    expect(visibleWalls({ width: 5, height: 3, terrain }, { x0: 1, y0: 1, x1: 4, y1: 2 })).toEqual([{ x: 1, y: 2 }]);
    expect(visibleWalls({ width: 5, height: 3 }, { x0: 0, y0: 0, x1: 4, y1: 2 })).toEqual([]);
  });

  it('fills each visible wall cell after the floor (3M.2)', () => {
    const calls: string[] = [];
    const ctx = jasmine.createSpyObj<CanvasRenderingContext2D>('ctx',
      ['setTransform', 'clearRect', 'fillRect', 'beginPath', 'moveTo', 'lineTo', 'stroke', 'strokeRect']);
    ctx.fillRect.and.callFake(((x: number, y: number, w: number, h: number) => { calls.push(`fill ${x},${y} ${w}x${h}`); }) as never);

    drawMap(ctx, { width: 5, height: 5, terrain: ['.....', '.##..', '.....', '.....', '.....'] }, { x: 0, y: 0, zoom: 1 }, view);

    expect(calls).toEqual(['fill 0,0 160x160', 'fill 32,32 32x32', 'fill 64,32 32x32']);
  });

  it('finds the visible terrain cells other than floor and wall, and styles each code (3M PR 5)', () => {
    const terrain = ['.~,', 'T=x', '#..'];
    expect(visibleTerrain({ width: 3, height: 3, terrain }, { x0: 0, y0: 0, x1: 2, y1: 2 })).toEqual([
      { x: 1, y: 0, code: '~' }, { x: 2, y: 0, code: ',' }, { x: 0, y: 1, code: 'T' }, { x: 1, y: 1, code: '=' }, { x: 2, y: 1, code: 'x' },
    ]);
    expect(visibleTerrain({ width: 3, height: 3, terrain }, { x0: 2, y0: 2, x1: 2, y1: 2 })).toEqual([]);
    expect(terrainStyle('~')).toBe(TERRAIN_STYLES['~']);
    expect(terrainStyle('?')).toBe(FALLBACK_TERRAIN_STYLE);
  });

  it('fills each terrain cell under the grid lines, then draws its pattern (3M PR 5)', () => {
    const fills: string[] = [];
    const ctx = jasmine.createSpyObj<CanvasRenderingContext2D>('ctx',
      ['setTransform', 'clearRect', 'fillRect', 'beginPath', 'moveTo', 'lineTo', 'stroke', 'strokeRect', 'quadraticCurveTo']);
    let style = '';
    Object.defineProperty(ctx, 'fillStyle', { set: (v: string) => { style = v; }, get: () => style });
    ctx.fillRect.and.callFake(((x: number, y: number) => { fills.push(`${style} ${x},${y}`); }) as never);

    drawMap(ctx, { width: 5, height: 5, terrain: ['.~...', '.....', '.....', '.....', '.....'] }, { x: 0, y: 0, zoom: 1 }, view);

    expect(fills[0]).toBe(`${DEFAULT_PALETTE.floor} 0,0`);
    expect(fills[1]).toBe(`${TERRAIN_STYLES['~'].fill} 32,0`);
    expect(ctx.quadraticCurveTo).toHaveBeenCalled();                    // the water's ripples
  });

  it('lists the terrain types a map uses in its legend, in the table order, with what they cost (3M PR 5)', () => {
    const legend = terrainLegend(['.=#', '~..'], TERRAIN_TYPES);
    expect(legend.map(e => e.code)).toEqual(['#', '~', '=']);
    expect(legend.map(e => e.text)).toEqual([
      'Wall — blocks movement and sight', 'Shallow water — costs 2', "Deep water — can't be crossed, can be seen across",
    ]);
    expect(legend[1].fill).toBe(TERRAIN_STYLES['~'].fill);
    expect(terrainLegend(['...'], TERRAIN_TYPES)).toEqual([]);
  });

  it('shades each level a step lighter and lists slope and cliff edges with the uphill side (3M PR 6)', () => {
    expect(heightShade(0)).toBe(0);
    expect(heightShade(2)).toBeGreaterThan(heightShade(1));
    expect(heightShade(9)).toBe(0.6);
    const hill = { width: 3, height: 2, heights: [[0, 1, 3], [0, 0, 0]] };
    expect(visibleHeightEdges(hill, { x0: 0, y0: 0, x1: 2, y1: 1 })).toEqual([
      { x: 0, y: 0, side: 'e', kind: 'slope', up: 1 },
      { x: 1, y: 0, side: 'e', kind: 'cliff', up: 1 },
      { x: 1, y: 0, side: 's', kind: 'slope', up: -1 },
      { x: 2, y: 0, side: 's', kind: 'cliff', up: -1 },
    ]);
    expect(visibleHeightEdges({ width: 3, height: 2 }, { x0: 0, y0: 0, x1: 2, y1: 1 })).toEqual([]);
  });
});
