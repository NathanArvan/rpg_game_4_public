import cases from '../../../../contracts/vision-cases.json';
import terrainFile from '../../../../contracts/terrain-types.json';
import { blankGrid, Cell, gridFromTerrain, parseHeights, TerrainInfo } from './pathfinder';
import { sees, visibleCells, visionRangeOf } from './vision';

/**
 * The vision cases shared with the server (contracts/vision-cases.json, SPRINT_3C A3): the server's VisionTests run the
 * same table, so the two can't drift apart.
 */
interface SharedCase {
  name: string;
  terrain?: string[];
  grid?: number[];
  heights?: string[];
  from: number[];
  vision: number;
  to: number[];
  sees: boolean;
}

const file = cases as unknown as { cases: SharedCase[] };
const at = ([x, y]: number[]): Cell => ({ x, y });
const types = (terrainFile as unknown as { terrainTypes: TerrainInfo[] }).terrainTypes;

describe('vision: shared cases', () => {
  it('loads the table', () => expect(file.cases.length).toBeGreaterThan(0));

  for (const c of file.cases) {
    it(c.name, () => {
      const heights = parseHeights(c.heights);
      const grid = c.terrain ? gridFromTerrain(c.terrain, types, heights) : blankGrid(c.grid![0], c.grid![1], null, heights);
      expect(sees(grid, at(c.from), c.vision, at(c.to))).toBe(c.sees);
    });
  }
});

describe('vision', () => {
  it('visibleCells lights what any eye sees, and nothing behind a wall', () => {
    const grid = gridFromTerrain(['.....', '..#..', '.....'], types);
    const lit = visibleCells(grid, [{ cell: { x: 0, y: 1 }, range: 8 }]);
    expect(lit.has('1,1')).toBeTrue();
    expect(lit.has('2,1')).toBeTrue(); // the wall itself
    expect(lit.has('4,1')).toBeFalse(); // behind it
    expect(lit.has('0,2')).toBeTrue();
  });

  it('visibleCells respects the range', () => {
    const lit = visibleCells(blankGrid(10, 1), [{ cell: { x: 0, y: 0 }, range: 3 }]);
    expect([...lit].sort()).toEqual(['0,0', '1,0', '2,0', '3,0']);
  });

  it('visionRangeOf: standing sees its range, down sees adjacent, dead sees nothing', () => {
    expect(visionRangeOf({ status: 'standing', visionRange: 10 })).toBe(10);
    expect(visionRangeOf({ status: 'downed', visionRange: 10 })).toBe(1);
    expect(visionRangeOf({ status: 'stable', visionRange: 10 })).toBe(1);
    expect(visionRangeOf({ status: 'dead', visionRange: 10 })).toBe(0);
  });
});
