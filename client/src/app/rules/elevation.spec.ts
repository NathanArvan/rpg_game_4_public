import terrainFile from '../../../../contracts/terrain-types.json';
import {
  acrossCliff, HIGH_GROUND_ACCURACY, heightAccuracy, inMeleeReach, MAX_HEIGHT_RANGE_BONUS, MAX_MELEE_HEIGHT_DIFFERENCE,
  rangeBonus, withinRange,
} from './elevation';
import { blankGrid, edgeKind, isPlain, parseHeights } from './pathfinder';

const elevation = (terrainFile as unknown as {
  elevation: { maxMeleeHeightDifference: number; highGroundAccuracy: number; maxHeightRangeBonus: number };
}).elevation;

describe('elevation', () => {
  it("mirrors the server's numbers (contracts/terrain-types.json)", () => {
    expect(MAX_MELEE_HEIGHT_DIFFERENCE).toBe(elevation.maxMeleeHeightDifference);
    expect(HIGH_GROUND_ACCURACY).toBe(elevation.highGroundAccuracy);
    expect(MAX_HEIGHT_RANGE_BONUS).toBe(elevation.maxHeightRangeBonus);
  });

  it('derives slopes and cliffs from the height difference', () => {
    const grid = blankGrid(4, 1, null, parseHeights(['0013']));
    expect(edgeKind(grid, { x: 0, y: 0 }, { x: 1, y: 0 })).toBe('flat');
    expect(edgeKind(grid, { x: 2, y: 0 }, { x: 1, y: 0 })).toBe('slope');
    expect(edgeKind(grid, { x: 2, y: 0 }, { x: 3, y: 0 })).toBe('cliff');
    expect(isPlain(grid)).toBeFalse();
    expect(isPlain(blankGrid(4, 1, null, parseHeights(['0000'])))).toBeTrue();
  });

  it('melee reaches up and down a slope, never across a cliff', () => {
    const grid = blankGrid(4, 1, null, parseHeights(['0120']));
    expect(inMeleeReach(grid, { x: 0, y: 0 }, { x: 1, y: 0 }, 1)).toBeTrue();
    expect(inMeleeReach(grid, { x: 2, y: 0 }, { x: 3, y: 0 }, 1)).toBeFalse();
    expect(acrossCliff(grid, { x: 2, y: 0 }, { x: 3, y: 0 }, 1)).toBeTrue();
    expect(acrossCliff(grid, { x: 0, y: 0 }, { x: 2, y: 0 }, 1)).toBeFalse(); // just too far
  });

  it('adds +1 range a level above the target, at most +3, and +2 to hit from above', () => {
    const grid = blankGrid(12, 1, null, parseHeights(['520000000000']));
    expect(rangeBonus(grid, { x: 0, y: 0 }, { x: 11, y: 0 })).toBe(3);
    expect(rangeBonus(grid, { x: 11, y: 0 }, { x: 1, y: 0 })).toBe(0);
    expect(withinRange(grid, { x: 1, y: 0 }, { x: 10, y: 0 }, 7)).toBeTrue();
    expect(withinRange(grid, { x: 1, y: 0 }, { x: 11, y: 0 }, 7)).toBeFalse();
    expect(heightAccuracy(grid, { x: 1, y: 0 }, { x: 5, y: 0 })).toBe(2);
    expect(heightAccuracy(grid, { x: 5, y: 0 }, { x: 1, y: 0 })).toBe(0);
  });
});
