import cases from '../../../../contracts/pathfinding-cases.json';
import { blankGrid, Cell, findPath, gridFromTerrain, pathCost, pathToward, reachable } from './pathfinder';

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
  mode?: string;
  path: number[][] | null;
  cost: number | null;
}

const file = cases as unknown as { cases: SharedCase[] };
const at = ([x, y]: number[]): Cell => ({ x, y });
const keys = (cells: number[][] | undefined) => new Set((cells ?? []).map(([x, y]) => `${x},${y}`));

describe('pathfinder: shared pathfinding cases', () => {
  it('loads the table', () => expect(file.cases.length).toBeGreaterThan(0));

  for (const c of file.cases) {
    it(c.name, () => {
      const grid = c.terrain ? gridFromTerrain(c.terrain) : blankGrid(c.grid![0], c.grid![1]);
      const obstacles = { blocked: keys(c.blocked), noEnd: keys(c.noEnd) };
      const from = at(c.from), to = at(c.to);
      const path = c.mode === 'toward' ? pathToward(grid, from, to, obstacles) : findPath(grid, from, to, obstacles);
      expect(path).toEqual(c.path ? c.path.map(at) : null);
      if (c.mode !== 'toward') expect(pathCost(grid, from, to, obstacles)).toBe(c.cost);
    });
  }
});

describe('pathfinder', () => {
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
});
