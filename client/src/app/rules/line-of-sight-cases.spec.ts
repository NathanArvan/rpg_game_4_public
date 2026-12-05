import cases from '../../../../contracts/line-of-sight-cases.json';
import terrainFile from '../../../../contracts/terrain-types.json';
import { lineOfSightClear } from './line-of-sight';
import { blankGrid, Cell, gridFromTerrain, parseHeights, TerrainInfo } from './pathfinder';

/**
 * The line-of-sight cases shared with the server (contracts/line-of-sight-cases.json, SPRINT_3M M13): the server's
 * LineOfSightTests run the same table, so the two can't drift apart. Every case is checked both ways round.
 */
interface SharedCase {
  name: string;
  terrain?: string[];
  grid?: number[];
  from: number[];
  to: number[];
  clear: boolean;
  heights?: string[];
}

const file = cases as unknown as { cases: SharedCase[] };
const at = ([x, y]: number[]): Cell => ({ x, y });
/** The server's terrain table (3M PR 5): which codes block sight. */
const types = (terrainFile as unknown as { terrainTypes: TerrainInfo[] }).terrainTypes;

describe('line of sight: shared cases', () => {
  it('loads the table', () => expect(file.cases.length).toBeGreaterThan(0));

  for (const c of file.cases) {
    it(c.name, () => {
      const heights = parseHeights(c.heights);
      const grid = c.terrain ? gridFromTerrain(c.terrain, types, heights) : blankGrid(c.grid![0], c.grid![1], null, heights);
      expect(lineOfSightClear(grid, at(c.from), at(c.to))).withContext('from → to').toBe(c.clear);
      expect(lineOfSightClear(grid, at(c.to), at(c.from))).withContext('to → from').toBe(c.clear);
    });
  }
});
