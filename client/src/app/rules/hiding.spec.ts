import { blankGrid, gridFromTerrain } from './pathfinder';
import { hiddenChip, hideWarning, isHideAbility, watchersOf, HIDDEN_ID } from './hiding';

describe('hiding (3C PR 4)', () => {
  it('finds the enemies that would see a cell, by vision range and line of sight', () => {
    const grid = blankGrid(10, 10);
    const enemies = [
      { name: 'Near', cell: { x: 3, y: 0 }, range: 6 },
      { name: 'Far', cell: { x: 9, y: 9 }, range: 6 },
    ];
    expect(watchersOf(grid, { x: 0, y: 0 }, enemies)).toEqual(['Near']);

    const walled = gridFromTerrain(['.#...', '.#...', '.#...', '.....', '.....']);
    expect(watchersOf(walled, { x: 0, y: 0 }, [{ name: 'Behind', cell: { x: 3, y: 0 }, range: 6 }])).toEqual([]);
  });

  it('words the warning for one, two or more watchers, and none for nobody', () => {
    expect(hideWarning([])).toBeNull();
    expect(hideWarning(['Goblin'])).toBe('⚠ Goblin can see you there — Hide will fail');
    expect(hideWarning(['Goblin', 'Ogre'])).toBe('⚠ Goblin and Ogre can see you there — Hide will fail');
    expect(hideWarning(['a', 'b', 'c'])).toBe('⚠ 3 enemies can see you there — Hide will fail');
  });

  it('knows a Hide ability by its stealth tag, and builds the derived chip', () => {
    expect(isHideAbility({ tags: ['stealth'] })).toBeTrue();
    expect(isHideAbility({ tags: ['melee'] })).toBeFalse();
    expect(hiddenChip().condition.id).toBe(HIDDEN_ID);
    expect(hiddenChip().condition.harmful).toBeFalse();
  });
});
