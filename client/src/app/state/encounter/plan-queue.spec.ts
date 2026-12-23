import { blankGrid, gridFromTerrain } from '../../rules/pathfinder';
import { AbilityDto, PlannedActionEntry } from '../../contracts/hub-contracts.generated';
import {
  DEFAULT_AP_COSTS, abilityUnavailableReason, apSpent, canAfford, canAffordEntry, canTargetWithAbility, describeQueue, entry,
  abilityTakesTargets, maxTargets, moveCellsUsed, projectedPosition, targetShapeError,
  abilityCellError, abilityTakesCell, estimateMoveToTarget, walkQueue, blockOf, entryMoves, skipsRoundReason, provokedBy, isMoveType,
  isPrepared, queuedPrepared, validatePlan, PREPARED_NOT_LAST, costsFor,
} from './plan-queue';
import { makeAbility, makePreparedAbility, TERRAIN_TYPES } from '../../testing/builders';

const move = (x: number, y: number): PlannedActionEntry => entry('move', { targetCell: { x, y } });
const melee = (id: string): PlannedActionEntry => entry('melee_attack', { targetCombatantId: id });
const defend: PlannedActionEntry = entry('defend');
const ability = (abilityId: string, target: string): PlannedActionEntry =>
  entry('ability', { abilityId, targetCombatantId: target });

const powerStrike: AbilityDto = makeAbility({ id: 'power_strike', name: 'Power Strike', apCost: 3, cooldown: 2, tags: ['melee'] });
const jab: AbilityDto = { ...powerStrike, id: 'jab', name: 'Jab', apCost: 1, cooldown: 0 };

describe('plan-queue', () => {
  it('adds up AP with the default costs (move 1, attacks 2, defend 1)', () => {
    expect(apSpent([move(1, 0), melee('g'), defend], DEFAULT_AP_COSTS)).toBe(4);
  });

  it('uses the costs the server sent', () => {
    expect(apSpent([melee('g')], { melee_attack: 3 })).toBe(3);
  });

  it('checks whether one more action fits the budget', () => {
    expect(canAfford([melee('g')], 'melee_attack', 4, DEFAULT_AP_COSTS)).toBeTrue();
    expect(canAfford([melee('g'), defend], 'melee_attack', 4, DEFAULT_AP_COSTS)).toBeFalse();
  });

  it('projects the position after the queued moves', () => {
    expect(projectedPosition({ x: 0, y: 0 }, [move(3, 0), melee('g'), move(3, 2)])).toEqual({ x: 3, y: 2 });
    expect(projectedPosition({ x: 1, y: 1 }, [defend])).toEqual({ x: 1, y: 1 });
  });

  it('measures each move from where the last one ends', () => {
    expect(moveCellsUsed({ x: 0, y: 0 }, [move(3, 0), move(3, 3)])).toBe(6);
    expect(moveCellsUsed({ x: 0, y: 0 }, [move(2, 0), move(0, 0)])).toBe(4);
  });

  it('describes a queue with step numbers, and a single action without', () => {
    const nameOf = (id: string) => (id === 'g' ? 'Goblin' : undefined);
    expect(describeQueue([melee('g')], nameOf)).toBe('Melee Attack on Goblin');
    expect(describeQueue([move(2, 3), melee('g')], nameOf)).toBe('1. Move to (2, 3) → 2. Melee Attack on Goblin');
  });

  // ----- Abilities (3B.3) -----

  it('prices abilities from their definition', () => {
    expect(apSpent([ability('power_strike', 'g'), move(1, 0)], DEFAULT_AP_COSTS, [powerStrike])).toBe(4);
    expect(canAffordEntry([move(1, 0)], ability('power_strike', 'g'), 4, DEFAULT_AP_COSTS, [powerStrike])).toBeTrue();
    expect(canAffordEntry([melee('g')], ability('power_strike', 'g'), 4, DEFAULT_AP_COSTS, [powerStrike])).toBeFalse();
  });

  it('counts an unknown ability as free (the server rejects it)', () => {
    expect(apSpent([ability('nope', 'g')], DEFAULT_AP_COSTS, [])).toBe(0);
  });

  it('says why an ability is unavailable, mirroring the server', () => {
    const all = [powerStrike, jab];
    expect(abilityUnavailableReason(powerStrike, [], 4, DEFAULT_AP_COSTS, all, {})).toBeNull();
    expect(abilityUnavailableReason(powerStrike, [], 4, DEFAULT_AP_COSTS, all, { power_strike: 1 }))
      .toBe('On cooldown for 1 more round');
    expect(abilityUnavailableReason(powerStrike, [], 4, DEFAULT_AP_COSTS, all, { power_strike: 2 }))
      .toBe('On cooldown for 2 more rounds');
    expect(abilityUnavailableReason(powerStrike, [ability('power_strike', 'g')], 10, DEFAULT_AP_COSTS, all, {}))
      .toBe('Already queued this round');
    expect(abilityUnavailableReason(powerStrike, [melee('g')], 4, DEFAULT_AP_COSTS, all, {})).toBe('Not enough AP left');
    // No cooldown: can repeat while AP lasts.
    expect(abilityUnavailableReason(jab, [ability('jab', 'g')], 4, DEFAULT_AP_COSTS, all, {})).toBeNull();
  });

  it('describes ability entries by name', () => {
    const nameOf = (id: string) => (id === 'g' ? 'Goblin' : undefined);
    const abilityNameOf = (id: string) => (id === 'power_strike' ? 'Power Strike' : undefined);
    expect(describeQueue([ability('power_strike', 'g')], nameOf, abilityNameOf)).toBe('Power Strike on Goblin');
    expect(describeQueue([move(1, 0), ability('power_strike', 'g')], nameOf, abilityNameOf))
      .toBe('1. Move to (1, 0) → 2. Power Strike on Goblin');
  });

  it('checks an ability target by side and status, like the server', () => {
    const hero = { id: 'h', combatantType: 'player', status: 'standing' };
    const friend = { id: 'f', combatantType: 'player', status: 'standing' };
    const goblin = { id: 'g', combatantType: 'monster', status: 'standing' };
    expect(canTargetWithAbility(hero, goblin, powerStrike)).toBeTrue();
    expect(canTargetWithAbility(hero, friend, powerStrike)).toBeFalse();
    expect(canTargetWithAbility(hero, hero, powerStrike)).toBeFalse();
    expect(canTargetWithAbility(hero, { ...goblin, status: 'dead' }, powerStrike)).toBeFalse();
    // A downed enemy can still be hit (a finishing blow).
    expect(canTargetWithAbility(hero, { ...goblin, status: 'downed' }, powerStrike)).toBeTrue();

    const mend: AbilityDto = { ...powerStrike, id: 'mend', targeting: { ...powerStrike.targeting, filter: 'ally', includeSelf: true } };
    expect(canTargetWithAbility(hero, friend, mend)).toBeTrue();
    expect(canTargetWithAbility(hero, hero, mend)).toBeTrue();
    expect(canTargetWithAbility(hero, goblin, mend)).toBeFalse();
  });
});

describe('multi-target abilities (3B.3)', () => {
  const twin: AbilityDto = makeAbility({ id: 'twin_shot', name: 'Twin Shot', apCost: 3, cooldown: 1,
    targeting: { kind: 'combatants', range: 8, count: 2 } });
  const cleave: AbilityDto = makeAbility({ id: 'cleave', name: 'Cleave', apCost: 3, cooldown: 2, targeting: { kind: 'auto' } });
  const many = (abilityId: string, ...ids: string[]) => entry('ability', { abilityId, targetCombatantIds: ids });

  it('mirrors the server: 1..count distinct picked targets for "combatants", none for "auto"', () => {
    expect(targetShapeError(twin, many('twin_shot', 'a', 'b'))).toBeNull();
    expect(targetShapeError(twin, many('twin_shot', 'a'))).toBeNull();
    expect(targetShapeError(twin, many('twin_shot'))).toBe('Twin Shot needs between 1 and 2 targets.');
    expect(targetShapeError(twin, many('twin_shot', 'a', 'b', 'c'))).toBe('Twin Shot can target at most 2.');
    expect(targetShapeError(twin, many('twin_shot', 'a', 'a'))).toBe("Twin Shot can't target the same combatant twice.");
    expect(targetShapeError(cleave, entry('ability', { abilityId: 'cleave' }))).toBeNull();
    expect(targetShapeError(cleave, ability('cleave', 'a'))).toBe("Cleave doesn't take a target.");
  });

  it('knows which abilities take picked targets, and how many', () => {
    expect([abilityTakesTargets(twin), maxTargets(twin)]).toEqual([true, 2]);
    expect([abilityTakesTargets(cleave), maxTargets(cleave)]).toEqual([false, 0]);
  });

  it('describes every picked target', () => {
    const names: Record<string, string> = { a: 'Goblin 1', b: 'Goblin 2' };
    expect(describeQueue([many('twin_shot', 'b', 'a')], id => names[id], () => 'Twin Shot')).toBe('Twin Shot on Goblin 2, Goblin 1');
    expect(describeQueue([entry('ability', { abilityId: 'cleave' })], id => names[id], () => 'Cleave')).toBe('Cleave');
  });
  describe('movement abilities (3B.3)', () => {
    const dash: AbilityDto = makeAbility({ id: 'dash', name: 'Dash', apCost: 1, cooldown: 2, tags: ['movement'],
      targeting: { kind: 'self', filter: 'ally', range: 0 }, move: { to: 'cell', maxCells: 3, usesMovementBudget: false } });
    const charge: AbilityDto = makeAbility({ id: 'charge', name: 'Charge', apCost: 3, cooldown: 2, tags: ['melee'],
      targeting: { range: 6 }, move: { to: 'target', maxCells: 6, usesMovementBudget: true } });
    const dashTo = (x: number, y: number) => entry('ability', { abilityId: 'dash', targetCell: { x, y } });

    it('moves the planner with Dash without using the movement budget', () => {
      const walk = walkQueue({ x: 0, y: 0 }, [move(6, 0), dashTo(9, 0)], [dash], 6);
      expect(walk).toEqual({ position: { x: 9, y: 0 }, cells: 6 });
      expect(projectedPosition({ x: 0, y: 0 }, [dashTo(3, 0)], [dash])).toEqual({ x: 3, y: 0 });
    });

    it('estimates a Charge toward the target, capped at the budget left', () => {
      const positions = { g: { x: 12, y: 0 } };
      const queue = [move(4, 0), ability('charge', 'g')];
      expect(walkQueue({ x: 0, y: 0 }, queue, [charge], 6, positions)).toEqual({ position: { x: 6, y: 0 }, cells: 6 });
      expect(moveCellsUsed({ x: 0, y: 0 }, [ability('charge', 'g')], [charge], 20, { g: { x: 5, y: 0 } })).toBe(4);
      expect(estimateMoveToTarget({ x: 5, y: 6 }, { x: 5, y: 5 }, 6)).toEqual({ end: { x: 5, y: 6 }, cells: 0, path: [{ x: 5, y: 6 }] });
    });

    it('checks a Dash cell like the server (maxCells from where the moves end, on the grid)', () => {
      expect(abilityCellError(dash, { x: 6, y: 0 }, { x: 9, y: 0 }, 6, 6, blankGrid(20, 20))).toBeNull();
      expect(abilityCellError(dash, { x: 6, y: 0 }, { x: 10, y: 0 }, 6, 6, blankGrid(20, 20))).toBe('Dash moves at most 3 movement; (10, 0) costs 4.');
      expect(abilityCellError(dash, { x: 0, y: 0 }, { x: -1, y: 0 }, 0, 6, blankGrid(20, 20))).toBe('Target cell is out of bounds (0–19, 0–19).');
      const budgeted: AbilityDto = { ...dash, move: { to: 'cell', maxCells: 3, usesMovementBudget: true } };
      expect(abilityCellError(budgeted, { x: 5, y: 0 }, { x: 7, y: 0 }, 5, 6, blankGrid(20, 20))).toBe('(7, 0) costs 2 movement; you have 1 left.');
    });

    it('measures moves in movement points over terrain (3M PR 5)', () => {
      const marsh = gridFromTerrain(['.~~,..'], TERRAIN_TYPES);
      // (1,0) and (2,0) are water, (3,0) rough ground: 2 points each.
      expect(moveCellsUsed({ x: 0, y: 0 }, [entry('move', { targetCell: { x: 4, y: 0 } })], [], 20, {}, marsh)).toBe(7);
      expect(abilityCellError(dash, { x: 0, y: 0 }, { x: 2, y: 0 }, 0, 6, marsh)).toBe('Dash moves at most 3 movement; (2, 0) costs 4.');
      // Charge stops before a step the cap can't pay for: two water steps use the 4-point cap, rough ground would be 6.
      expect(estimateMoveToTarget({ x: 0, y: 0 }, { x: 5, y: 0 }, 4, marsh)).toEqual(
        { end: { x: 2, y: 0 }, cells: 4, path: [{ x: 0, y: 0 }, { x: 1, y: 0 }, { x: 2, y: 0 }] });
    });

    it('knows Dash takes a cell and checks the target shape', () => {
      expect(abilityTakesCell(dash)).toBeTrue();
      expect(abilityTakesCell(charge)).toBeFalse();
      expect(abilityTakesTargets(dash)).toBeFalse();
      expect(targetShapeError(dash, dashTo(1, 0))).toBeNull();
      // A missing cell is reported with the move (validatePlan), not as a target-shape error.
      expect(targetShapeError(dash, entry('ability', { abilityId: 'dash' }))).toBeNull();
      expect(targetShapeError(charge, entry('ability', { abilityId: 'charge', targetCombatantId: 'g', targetCell: { x: 1, y: 0 } })))
        .toBe("Charge doesn't take a target cell.");
    });

    it('describes a Dash with its cell', () => {
      expect(describeQueue([dashTo(3, 4)], () => undefined, () => 'Dash')).toBe('Dash to (3, 4)');
    });
  });
});

describe('conditions at planning (3B.4 PR 3)', () => {
  const stunned = { kind: 'all', conditionName: 'Stunned' };
  const rooted = { kind: 'move', conditionName: 'Rooted' };
  const dash: AbilityDto = makeAbility({ id: 'dash', name: 'Dash', apCost: 1, cooldown: 2, move: { to: 'cell', maxCells: 3, usesMovementBudget: false } });

  it('says why a combatant skips the round: stunned, or no AP', () => {
    expect(skipsRoundReason({ characterName: 'Brakka', maxAp: 4, blocks: [stunned] })).toBe("Brakka is Stunned and can't act this round.");
    expect(skipsRoundReason({ characterName: 'Brakka', maxAp: 0, blocks: [] })).toBe("Brakka has no AP this round and can't act.");
    expect(skipsRoundReason({ characterName: 'Brakka', maxAp: 3, blocks: [rooted] })).toBeNull();
  });

  it('knows which entries move their user', () => {
    expect(entryMoves(move(1, 0), [])).toBeTrue();
    expect(entryMoves(entry('ability', { abilityId: 'dash', targetCell: { x: 1, y: 0 } }), [dash])).toBeTrue();
    expect(entryMoves(melee('g'), [])).toBeFalse();
    expect(blockOf([rooted], 'move')).toEqual(rooted);
    expect(blockOf([rooted], 'all')).toBeUndefined();
  });

  it('marks an ability that requires Channeling as unavailable off a ley point (3M.5)', () => {
    const burst = makeAbility({ id: 'ley_burst', name: 'Ley Burst', apCost: 2, cooldown: 3, requiresChanneling: true });
    expect(abilityUnavailableReason(burst, [], 4, DEFAULT_AP_COSTS, [burst], {}, [], false)).toBe('Needs you on a ley point');
    expect(abilityUnavailableReason(burst, [], 4, DEFAULT_AP_COSTS, [burst], {}, [], true)).toBeNull();
    expect(abilityUnavailableReason(burst, [], 4, DEFAULT_AP_COSTS, [burst], {}, [])).toBeNull(); // unknown: the server checks
  });

  it('marks an ability that moves as unavailable while Rooted', () => {
    expect(abilityUnavailableReason(dash, [], 4, DEFAULT_AP_COSTS, [dash], {}, [rooted])).toBe("Rooted: can't move");
    expect(abilityUnavailableReason(powerStrike, [], 4, DEFAULT_AP_COSTS, [powerStrike], {}, [rooted])).toBeNull();
  });

  describe('Disengage and the threat preview (3B.6)', () => {
    const disengage = (x: number, y: number): PlannedActionEntry => entry('disengage', { targetCell: { x, y } });

    it('treats a Disengage as a move that costs 2 AP', () => {
      expect(isMoveType('disengage')).toBeTrue();
      expect(entryMoves(disengage(1, 0), [])).toBeTrue();
      expect(apSpent([disengage(1, 0), move(2, 0)], DEFAULT_AP_COSTS)).toBe(3);
      expect(moveCellsUsed({ x: 0, y: 0 }, [move(3, 0), disengage(3, 3)])).toBe(6);
      expect(projectedPosition({ x: 0, y: 0 }, [disengage(2, 1)])).toEqual({ x: 2, y: 1 });
      expect(describeQueue([disengage(5, 6)], () => undefined)).toBe('Disengage to (5, 6)');
    });

    it('finds the enemies whose reach a path steps out of, once each', () => {
      const goblin = { id: 'g', name: 'Goblin', position: { x: 6, y: 5 } };
      const brute = { id: 'b', name: 'Brute', position: { x: 4, y: 7 } };
      const far = { id: 'f', name: 'Far', position: { x: 15, y: 15 } };
      // (5,5) → (4,5) → (3,5): leaves the Goblin on step 1; the Brute (4,7) is never in reach.
      expect(provokedBy([{ x: 5, y: 5 }, { x: 4, y: 5 }, { x: 3, y: 5 }], [goblin, brute, far])).toEqual([goblin]);
      // Walking up to the Goblin (entering reach) and circling it provoke nothing.
      expect(provokedBy([{ x: 3, y: 5 }, { x: 4, y: 5 }, { x: 5, y: 5 }], [goblin])).toEqual([]);
      expect(provokedBy([{ x: 5, y: 5 }, { x: 5, y: 6 }, { x: 6, y: 6 }], [goblin])).toEqual([]);
      // Passing by: in and out of reach.
      expect(provokedBy([{ x: 4, y: 3 }, { x: 5, y: 4 }, { x: 6, y: 3 }, { x: 7, y: 2 }], [goblin])).toEqual([goblin]);
    });
  });
});

describe('prepared reactions (3B.6 PR 2)', () => {
  const brace = makePreparedAbility();
  const prepared = entry('ability', { abilityId: 'brace' });
  const facts = { maxAp: 4, movementRange: 6, abilities: [brace], cooldowns: {}, start: { x: 0, y: 0 }, gridWidth: 20, gridHeight: 20 };

  it('knows a prepared ability and the one ending a queue', () => {
    expect(isPrepared(brace)).toBeTrue();
    expect(isPrepared(makeAbility())).toBeFalse();
    expect(queuedPrepared([move(1, 0), prepared], [brace])).toBe(brace);
    expect(queuedPrepared([prepared, move(1, 0)], [brace])).toBeUndefined();
    expect(queuedPrepared([], [brace])).toBeUndefined();
  });

  it('takes no target and must be last, in the server\'s words', () => {
    expect(validatePlan([move(2, 0), prepared], facts)).toEqual({ error: null, ap: 3, cells: 2 });
    expect(validatePlan([prepared, defend], facts).error).toBe(PREPARED_NOT_LAST);
    expect(validatePlan([entry('ability', { abilityId: 'brace', targetCombatantId: 'g' })], facts).error).toBe("Brace doesn't take a target.");
  });

  it('makes every other ability unavailable once it ends the queue', () => {
    expect(abilityUnavailableReason(powerStrike, [prepared], 10, DEFAULT_AP_COSTS, [brace, powerStrike], {}))
      .toBe('A prepared reaction ends the queue');
    expect(abilityUnavailableReason(brace, [move(1, 0)], 4, DEFAULT_AP_COSTS, [brace], {})).toBeNull();
  });
});

describe('plan-queue on a map with walls (3M.2)', () => {
  const grid = gridFromTerrain(['......', '..#...', '..#...', '..#...', '......']);

  it('measures moves along the path around a wall', () => {
    expect(walkQueue({ x: 1, y: 2 }, [entry('move', { targetCell: { x: 3, y: 2 } })], [], 8, {}, grid))
      .toEqual({ position: { x: 3, y: 2 }, cells: 6 });
  });

  it('estimates a Charge along the path, around the wall', () => {
    const estimate = estimateMoveToTarget({ x: 1, y: 2 }, { x: 4, y: 2 }, 6, grid);
    expect(estimate.cells).toBe(5);
    expect(estimate.end).toEqual({ x: 4, y: 1 });
    expect(estimate.path.length).toBe(6);
  });
});


describe('a combatant\'s own AP costs (H2.1, SPRINT_H2_1 T6)', () => {
  it('merges a trait hook\'s costs over the phase\'s, leaving the rest', () => {
    const medic = costsFor({ apCosts: { stabilize: 1 } }, DEFAULT_AP_COSTS);
    expect(medic['stabilize']).toBe(1);
    expect(medic['disengage']).toBe(2);
    expect(costsFor({ apCosts: {} }, DEFAULT_AP_COSTS)).toBe(DEFAULT_AP_COSTS);
    expect(costsFor(null, DEFAULT_AP_COSTS)).toBe(DEFAULT_AP_COSTS);
  });

  it('lets a 1-AP Disengage fit where a 2-AP one doesn\'t', () => {
    const queue = [entry('melee_attack', { targetCombatantId: 'g' })];
    expect(canAfford(queue, 'disengage', 3, DEFAULT_AP_COSTS, [])).toBeFalse();
    expect(canAfford(queue, 'disengage', 3, costsFor({ apCosts: { disengage: 1 } }, DEFAULT_AP_COSTS), [])).toBeTrue();
  });
});
