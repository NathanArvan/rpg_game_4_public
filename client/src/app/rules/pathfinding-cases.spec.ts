import cases from '../../../../contracts/pathfinding-cases.json';
import terrainFile from '../../../../contracts/terrain-types.json';
import { TERRAIN_TYPES } from '../testing/builders';
import { BODY_MOVE_COST, blankGrid, describeTerrain, terrainAt, Cell, findPath, gridFromTerrain, parseHeights, pathCost, pathToward, reachable, SLOPE_UP_COST, TerrainInfo } from './pathfinder';

/**
 * The pathfinding cases shared with the server (contracts/pathfinding-cases.json, SPRINT_3M M12): the server's
 * PathfinderTests run the same table, so the two pathfinders can't drift apart.
 */
interface SharedCase {
  name: string;
  terrain?: string[];
  grid?: number[];
  from: number[];
  to: number[];
  blocked?: number[][];
  noEnd?: number[][];
  bodies?: number[][];
  mode?: string;
  path: number[][] | null;
  cost: number | null;
  heights?: string[];
}

const file = cases as unknown as { cases: SharedCase[] };
const at = ([x, y]: number[]): Cell => ({ x, y });
const keys = (cells: number[][] | undefined) => new Set((cells ?? []).map(([x, y]) => `${x},${y}`));
/** The server's terrain table (3M PR 5, contracts/terrain-types.json): costs and flags come from it, never from here. */
const terrain = terrainFile as unknown as { terrainTypes: TerrainInfo[]; bodyMoveCost: number; elevation: { slopeUpCost: number } };

describe('pathfinder: shared pathfinding cases', () => {
  it('loads the table', () => expect(file.cases.length).toBeGreaterThan(0));

  for (const c of file.cases) {
    it(c.name, () => {
      const heights = parseHeights(c.heights);
      const grid = c.terrain ? gridFromTerrain(c.terrain, terrain.terrainTypes, heights) : blankGrid(c.grid![0], c.grid![1], null, heights);
      const bodies = keys(c.bodies);
      const obstacles = { blocked: keys(c.blocked), noEnd: new Set([...keys(c.noEnd), ...bodies]), bodies };
      const from = at(c.from), to = at(c.to);
      const path = c.mode === 'toward' ? pathToward(grid, from, to, obstacles) : findPath(grid, from, to, obstacles);
      expect(path).toEqual(c.path ? c.path.map(at) : null);
      if (c.mode !== 'toward') expect(pathCost(grid, from, to, obstacles)).toBe(c.cost);
    });
  }
});

describe('pathfinder', () => {
  it("mirrors the server's body cost", () => expect(BODY_MOVE_COST).toBe(terrain.bodyMoveCost));
  it("mirrors the server's slope cost (3M PR 6)", () => expect(SLOPE_UP_COST).toBe(terrain.elevation.slopeUpCost));
  it("builds test maps with the server's terrain table", () => expect(TERRAIN_TYPES as TerrainInfo[]).toEqual(terrain.terrainTypes));

  it('walks the old straight path on every pair of an open 7×7 map', () => {
    const grid = blankGrid(7, 7);
    for (let a = 0; a < 49; a++) for (let b = 0; b < 49; b++) {
      const from = { x: a % 7, y: Math.floor(a / 7) }, to = { x: b % 7, y: Math.floor(b / 7) };
      const expected = [from];
      let { x, y } = from;
      while (x !== to.x || y !== to.y) { x += Math.sign(to.x - x); y += Math.sign(to.y - y); expected.push({ x, y }); }
      expect(findPath(grid, from, to)).toEqual(expected);
    }
  });

  it('lists reachable cells by cost, around walls and blocked cells', () => {
    const grid = gridFromTerrain(['....', '.#..', '....']);
    const cells = reachable(grid, { x: 0, y: 0 }, 2, { blocked: new Set(['2,0']), noEnd: new Set() });
    expect(cells.get('0,0')).toBe(0);
    expect(cells.get('1,0')).toBe(1);
    expect(cells.get('0,2')).toBe(2);
    expect(cells.has('1,1')).toBeFalse();
    expect(cells.has('2,0')).toBeFalse();
    expect(cells.has('1,2')).toBeFalse();
  });

  it('describes terrain for tooltips from the server table (3M PR 5)', () => {
    const grid = gridFromTerrain(['.~T=x'], terrain.terrainTypes);
    const text = [0, 1, 2, 3, 4].map(x => describeTerrain(terrainAt(grid, { x, y: 0 })));
    expect(text).toEqual([
      null, 'Shallow water — costs 2', 'Thicket — costs 2, blocks sight', "Deep water — can't be crossed, can be seen across",
      "Chasm — can't be crossed, can be seen across",
    ]);
    // Without the server's table only floor and wall are known; anything else reads as floor.
    expect(terrainAt(gridFromTerrain(['~']), { x: 0, y: 0 }).name).toBe('Floor');
  });
});
