import cases from '../../../../contracts/ley-field-cases.json';
import { compileLeyField, leyAt } from './ley-field';
import { leyPointFromFile } from '../testing/builders';
import { blankGrid, Cell, gridFromTerrain } from './pathfinder';

/**
 * The ley field cases shared with the server (contracts/ley-field-cases.json, SPRINT_3M M15): the server's LeyFieldTests
 * run the same table, so shapes and overlaps can't drift apart.
 */
interface FilePoint {
  id: string; shape: string; power: number; aspect?: string; at?: number[]; radius?: number; path?: number[][];
}

interface SharedCase {
  name: string;
  terrain?: string[];
  grid?: number[];
  leyPoints: FilePoint[];
  cells: { at: number[]; power: number; aspects: [string, number][] }[];
}

const file = cases as unknown as { cases: SharedCase[] };
const at = ([x, y]: number[]): Cell => ({ x, y });


describe('ley field: shared cases', () => {
  it('loads the table', () => expect(file.cases.length).toBeGreaterThan(0));

  for (const c of file.cases) {
    it(c.name, () => {
      const grid = c.terrain ? gridFromTerrain(c.terrain) : blankGrid(c.grid![0], c.grid![1]);
      const field = compileLeyField(c.leyPoints.map(leyPointFromFile), grid);
      const actual: string[] = [];
      for (let y = 0; y < grid.height; y++)
        for (let x = 0; x < grid.width; x++) {
          const cell = leyAt(field, { x, y });
          if (cell) actual.push(`(${x},${y}) p${cell.power} [${cell.aspects.map(a => `${a.name} ${a.power}`).join(', ')}]`);
        }
      const expected = c.cells.map(e => `(${e.at[0]},${e.at[1]}) p${e.power} [${e.aspects.map(([n, p]) => `${n} ${p}`).join(', ')}]`);
      expect(actual).toEqual(expected);
    });
  }
});
