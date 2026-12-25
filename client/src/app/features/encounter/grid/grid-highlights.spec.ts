import { PlannedActionEntry } from '../../../contracts/hub-contracts.generated';
import { DEFAULT_AP_COSTS, entry } from '../../../state/encounter/plan-queue';
import { Combatant } from '../../../state/encounter/encounter.model';
import { Position } from '../../../state/map/map.state.model';
import { makeAbility, makeCombatant, TERRAIN_TYPES } from '../../../testing/builders';
import { gridFromTerrain } from '../../../rules/pathfinder';
import {
  CLIFF_TEXT, HighlightInput, cellKey, computeHighlights, highGroundText, noSightText, obstaclesFor, occupantsByCell, sightWarning,
  threatText,
} from './grid-highlights';

describe('grid highlights (SPRINT_3M M2)', () => {
  const hero = makeCombatant({ id: 'hero', characterName: 'Hero', movementRange: 2, maxAp: 4 });
  const goblin = makeCombatant({ id: 'goblin', characterName: 'Goblin', combatantType: 'monster' });

  const input = (overrides: Partial<HighlightInput> & { positions: Record<string, Position> }): HighlightInput => ({
    width: 10, height: 10, combatants: [hero, goblin], shownPositions: overrides.positions, apCosts: DEFAULT_AP_COSTS,
    mover: { combatant: hero, queue: [], moveType: 'move' }, showThreats: true, armed: null, hoveredId: null,
    myPlans: {}, enemyPlans: {}, selectedPlan: [], ...overrides,
  });
  const keys = (set: Iterable<string>) => [...set].sort();

  it("highlights the free cells within the mover's movement range, not its own cell or an occupied one", () => {
    const hl = computeHighlights(input({ positions: { hero: { x: 0, y: 0 }, goblin: { x: 2, y: 2 } } }));
    expect(keys(hl.inRange)).toEqual(keys(['1,0', '2,0', '0,1', '1,1', '2,1', '0,2', '1,2']));
    expect(hl.classes['1,1']).toBe('in-range');
    expect(hl.classes['2,2']).toBeUndefined();
  });

  it('shows reachable cells by movement points over terrain (3M PR 5)', () => {
    // Shallow water costs 2: with 2 points the hero gets one cell into it, two along the dry row.
    const hl = computeHighlights(input({
      positions: { hero: { x: 0, y: 0 }, goblin: { x: 9, y: 9 } },
      terrain: ['....', '~~~~', '~~~~', '....'], terrainTypes: TERRAIN_TYPES,
    }));
    expect(keys(hl.inRange)).toEqual(keys(['1,0', '2,0', '0,1', '1,1']));
  });

  it('lets paths cross bodies at a cost but never end on one (3M PR 5)', () => {
    const body = makeCombatant({ id: 'body', combatantType: 'monster', status: 'dead' });
    const ally = makeCombatant({ id: 'ally', status: 'downed' });
    const obstacles = obstaclesFor(hero, [hero, goblin, body, ally],
      { hero: { x: 0, y: 0 }, goblin: { x: 5, y: 5 }, body: { x: 1, y: 0 }, ally: { x: 0, y: 1 } });
    expect([...obstacles.blocked]).toEqual(['5,5']);
    expect(keys(obstacles.bodies!)).toEqual(['0,1', '1,0']);
    expect(keys(obstacles.noEnd)).toEqual(['0,1', '1,0']);

    // In a corridor, with 2 points: crossing the body at (1,0) costs 2, so (2,0) is out of reach and (1,0) isn't an end.
    const hl = computeHighlights(input({
      combatants: [hero, goblin, body], terrain: ['....', '####'], terrainTypes: TERRAIN_TYPES,
      positions: { hero: { x: 0, y: 0 }, goblin: { x: 3, y: 0 }, body: { x: 1, y: 0 } },
    }));
    expect(hl.inRange.size).toBe(0);
  });

  it('measures from where the queued moves end, with the cells they used taken off', () => {
    const queue: PlannedActionEntry[] = [entry('move', { targetCell: { x: 1, y: 0 } })];
    const hl = computeHighlights(input({
      positions: { hero: { x: 0, y: 0 }, goblin: { x: 9, y: 9 } },
      mover: { combatant: hero, queue, moveType: 'move' },
    }));
    expect(keys(hl.inRange)).toEqual(keys(['0,0', '2,0', '0,1', '1,1', '2,1'])); // 1 cell left, from (1, 0)
  });

  it('shows no move range while an ability is armed, nor for a mover that is Rooted or out of AP', () => {
    const positions = { hero: { x: 0, y: 0 }, goblin: { x: 9, y: 9 } };
    const armed = { ability: makeAbility(), user: hero, queue: [] };
    expect(computeHighlights(input({ positions, armed })).inRange.size).toBe(0);
    const rooted: Combatant = { ...hero, blocks: [{ kind: 'move', conditionId: 'rooted', conditionName: 'Rooted' }] };
    expect(computeHighlights(input({ positions, mover: { combatant: rooted, queue: [], moveType: 'move' } })).inRange.size).toBe(0);
    const broke: Combatant = { ...hero, maxAp: 0 };
    expect(computeHighlights(input({ positions, mover: { combatant: broke, queue: [], moveType: 'move' } })).inRange.size).toBe(0);
  });

  it('hatches move cells that step out of an enemy\'s reach, with who would strike in the tooltip', () => {
    const hl = computeHighlights(input({ positions: { hero: { x: 1, y: 1 }, goblin: { x: 2, y: 1 } } }));
    expect(hl.threatened.has('0,1')).toBeTrue();                     // leaves the goblin's reach
    expect(hl.threatened.has('1,2')).toBeFalse();                    // still next to it
    expect(hl.classes['0,1']).toBe('in-range exit threatened'); // on the map's edge: an Escape could follow
    expect(hl.titles['0,1']).toBe(threatText(['Goblin']));
    expect(computeHighlights(input({ positions: { hero: { x: 1, y: 1 }, goblin: { x: 2, y: 1 } }, showThreats: false })).threatened.size)
      .toBe(0);                                                      // Disengage armed
  });

  it("highlights an armed ability's reach from where the user's moves end", () => {
    const ability = makeAbility({ id: 'firebolt', targeting: { range: 2 } });
    const hl = computeHighlights(input({
      positions: { hero: { x: 0, y: 0 }, goblin: { x: 9, y: 9 } }, armed: { ability, user: hero, queue: [] },
    }));
    expect(hl.abilityRange.size).toBe(8);                            // the 3×3 corner minus the hero's cell
    expect(hl.classes['2,2']).toBe('ability-range');
  });

  it("highlights where Dash can go, and Charge's expected run to the hovered target", () => {
    const dash = makeAbility({ id: 'dash', move: { to: 'cell', maxCells: 2, usesMovementBudget: false }, targeting: { kind: 'self' } });
    const dashHl = computeHighlights(input({
      positions: { hero: { x: 0, y: 0 }, goblin: { x: 2, y: 0 } }, armed: { ability: dash, user: hero, queue: [] },
    }));
    expect(dashHl.abilityMove.has('2,2')).toBeTrue();
    expect(dashHl.abilityMove.has('2,0')).toBeFalse();               // the goblin is there
    expect(dashHl.abilityMove.has('3,0')).toBeFalse();               // too far

    const charge = makeAbility({ id: 'charge', move: { to: 'target', maxCells: 4, usesMovementBudget: false }, targeting: { range: 5 } });
    const chargeHl = computeHighlights(input({
      positions: { hero: { x: 0, y: 0 }, goblin: { x: 4, y: 0 } }, armed: { ability: charge, user: hero, queue: [] }, hoveredId: 'goblin',
    }));
    expect(keys(chargeHl.chargePath)).toEqual(['1,0', '2,0', '3,0']);
  });

  it('marks ghost cells for queued moves, and numbers the selected queue\'s moves to free cells', () => {
    const plan = [entry('move', { targetCell: { x: 3, y: 3 } }), entry('defend'), entry('move', { targetCell: { x: 4, y: 4 } })];
    const hl = computeHighlights(input({
      positions: { hero: { x: 0, y: 0 }, goblin: { x: 4, y: 4 } }, mover: null,
      myPlans: { hero: plan }, enemyPlans: { goblin: [entry('move', { targetCell: { x: 5, y: 5 } })] }, selectedPlan: plan,
    }));
    expect(keys(hl.ghost)).toEqual(['3,3', '4,4']);
    expect(keys(hl.enemyGhost)).toEqual(['5,5']);
    expect(hl.ghostSteps).toEqual({ '3,3': 1 });                     // (4, 4) has a token on it
    expect(hl.classes['5,5']).toBe('enemy-ghost');
  });

  it('finds the first combatant in order on each cell', () => {
    const byCell = occupantsByCell([hero, goblin], { hero: { x: 2, y: 2 }, goblin: { x: 2, y: 2 } });
    expect(byCell.get(cellKey(2, 2))?.id).toBe('hero');
  });

  it('names several provokers in one sentence', () => {
    expect(threatText(['A', 'B', 'C'])).toBe('Provokes opportunity attacks from A, B and C (if they stay put). Disengage avoids it.');
  });

  describe('on a map with walls (3M.2)', () => {
    // A wall at x = 2, rows 0–1: the hero (move 2) at (1, 1) can only just get round its end.
    const terrain = ['..#.......', '..#.......', '..........', '..........', '..........', '..........', '..........', '..........', '..........', '..........'];
    const positions = { hero: { x: 1, y: 1 }, goblin: { x: 9, y: 9 } };

    it('shows only cells reachable by path, never a wall', () => {
      const hl = computeHighlights(input({ positions, terrain }));
      expect(hl.inRange.has('2,1')).toBeFalse();   // wall
      expect(hl.inRange.has('3,1')).toBeFalse();   // 2 cells away in a line, but the path round the wall is longer
      expect(hl.inRange.has('2,2')).toBeTrue();    // round the end of the wall, not cutting its corner: (1,2) → (2,2)
      expect(hl.inRange.has('3,2')).toBeFalse();   // (1,2) → (2,2) → (3,2) is 3 cells
    });

    it('previews the path to the hovered cell, labelled as a forecast after earlier actions', () => {
      const hl = computeHighlights(input({ positions, terrain, hoveredCell: { x: 2, y: 2 } }));
      expect(hl.movePath).toEqual([{ x: 1, y: 1 }, { x: 1, y: 2 }, { x: 2, y: 2 }]);
      expect(hl.movePathForecast).toBeFalse();
      expect(hl.classes['1,2']).toContain('path-preview');
      expect(hl.titles['2,2']).toBe('Path: 2 cells');

      const later = computeHighlights(input({
        positions, terrain, hoveredCell: { x: 1, y: 3 },
        mover: { combatant: hero, queue: [entry('defend')], moveType: 'move' },
      }));
      expect(later.movePathForecast).toBeTrue();
      expect(later.titles['1,3']).toContain('Forecast path');
    });

    it('previews no path to a cell out of range', () => {
      expect(computeHighlights(input({ positions, terrain, hoveredCell: { x: 9, y: 0 } })).movePath).toEqual([]);
    });

    it('walks around a standing enemy, and its corner can\'t be cut', () => {
      const hl = computeHighlights(input({ positions: { hero: { x: 0, y: 0 }, goblin: { x: 1, y: 0 } }, hoveredCell: { x: 1, y: 1 } }));
      expect(hl.movePath).toEqual([{ x: 0, y: 0 }, { x: 0, y: 1 }, { x: 1, y: 1 }]);
      expect(hl.inRange.has('2,0')).toBeFalse(); // round the goblin is 3 cells
    });
  });

  describe('line of sight (3M PR 3)', () => {
    // A pillar at (2, 1) between the hero (0, 1) and the goblin (4, 1).
    const terrain = ['.....', '..#..', '.....'];
    const positions = { hero: { x: 0, y: 1 }, goblin: { x: 4, y: 1 } };
    const ally = makeCombatant({ id: 'ally', characterName: 'Ally' });

    it('greys an enemy the planner cannot see, with the tooltip', () => {
      const hl = computeHighlights(input({ width: 5, height: 3, positions, terrain }));
      expect(hl.outOfSight.get('goblin')).toBe(noSightText({ x: 0, y: 1 }));
      expect(hl.outOfSight.get('goblin')).toBe('No line of sight from (0, 1)');
    });

    it('measures from where the queued moves end', () => {
      const queue = [entry('move', { targetCell: { x: 1, y: 0 } })];
      const hl = computeHighlights(input({
        width: 5, height: 3, positions, terrain, mover: { combatant: hero, queue, moveType: 'move' },
      }));
      expect(hl.outOfSight.size).toBe(0); // (1, 0) sees (4, 1) over the pillar
    });

    it('greys nobody on a map without walls, and never allies for a plain click', () => {
      expect(computeHighlights(input({ width: 5, height: 3, positions })).outOfSight.size).toBe(0);
      const hl = computeHighlights(input({
        width: 5, height: 3, terrain, combatants: [hero, goblin, ally], positions: { ...positions, ally: { x: 4, y: 0 } },
      }));
      expect(hl.outOfSight.has('ally')).toBeFalse();
    });

    it("with an ability armed, greys the targets it may be planned on that it can't see", () => {
      const mend = makeAbility({ id: 'mend', targeting: { kind: 'combatant', filter: 'ally', range: 3 } });
      const hl = computeHighlights(input({
        width: 5, height: 3, terrain, combatants: [hero, goblin, ally], positions: { ...positions, ally: { x: 4, y: 1 } },
        armed: { ability: mend, user: hero, queue: [] },
      }));
      expect(hl.outOfSight.has('ally')).toBeTrue();
      expect(hl.outOfSight.has('goblin')).toBeFalse(); // not a Mend target
    });

    it('warns about a queued attack the planner cannot see from there, and not once a move gets it into view', () => {
      const grid = gridFromTerrain(terrain);
      const ranged = entry('ranged_attack', { targetCombatantId: 'goblin' });
      expect(sightWarning(grid, hero, [ranged], positions)).toBe('No line of sight from (0, 1) right now');
      expect(sightWarning(grid, hero, [entry('move', { targetCell: { x: 1, y: 0 } }), ranged], positions)).toBeNull();
      expect(sightWarning(gridFromTerrain(['.....', '.....', '.....']), hero, [ranged], positions)).toBeNull();
    });
  });

  describe('heights (3M PR 6)', () => {
    // The hero at (1,1) on a knoll one level up; a goblin below it at (2,1); another on a ledge two levels above it at (0,1).
    const ledge = makeCombatant({ id: 'ledge', characterName: 'Ledge', combatantType: 'monster' });
    const heights = [[0, 0, 0, 0], [3, 1, 0, 0], [0, 0, 0, 0]];
    const positions = { hero: { x: 1, y: 1 }, goblin: { x: 2, y: 1 }, ledge: { x: 0, y: 1 } };
    const base = { width: 4, height: 3, combatants: [hero, goblin, ledge], positions, heights };

    it('marks a target the planner would hit from higher ground, and one across a cliff', () => {
      const hl = computeHighlights(input(base));
      expect(hl.highGround.get('goblin')).toBe(highGroundText({ x: 1, y: 1 }, 2));
      expect(hl.highGround.get('goblin')).toBe('▲ High ground from (1, 1): +2 to hit');
      expect(hl.highGround.has('ledge')).toBeFalse();
      expect(hl.acrossCliff.has('goblin')).toBeFalse();     // one level: melee reaches
      expect(hl.acrossCliff.get('ledge')).toBe(`${CLIFF_TEXT}: a click shoots instead`);
      expect(hl.acrossCliffGreyed).toBeFalse();              // a plain click shoots: not greyed
    });

    it('greys a target across a cliff while a melee ability is armed', () => {
      const strike = makeAbility({ id: 'power_strike', tags: ['melee'], targeting: { kind: 'combatant', filter: 'enemy', range: 1 } });
      const hl = computeHighlights(input({ ...base, armed: { ability: strike, user: hero, queue: [] } }));
      expect(hl.acrossCliff.get('ledge')).toBe(CLIFF_TEXT);
      expect(hl.acrossCliffGreyed).toBeTrue();
    });

    it('notes nothing on a flat map', () => {
      const hl = computeHighlights(input({ ...base, heights: null }));
      expect(hl.highGround.size).toBe(0);
      expect(hl.acrossCliff.size).toBe(0);
    });

    it('charges a slope step up in the move range', () => {
      // 2 points from (0,0): (1,0) is a level up (1 + 1), so (2,0) beyond it is out of reach.
      const hl = computeHighlights(input({
        width: 4, height: 1, positions: { hero: { x: 0, y: 0 }, goblin: { x: 3, y: 0 } }, heights: [[0, 1, 1, 1]],
      }));
      expect([...hl.inRange]).toEqual(['1,0']);
    });
  });
});
