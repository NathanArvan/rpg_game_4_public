import { AbilityDto, PlannedActionEntry } from '../contracts/hub-contracts.generated';
import { entry } from '../state/encounter/plan-queue';
import { STAMINA_RULES, makeAbility, makeCombatant, makeStamina } from '../testing/builders';
import { forecastStamina, forecastWarning } from './stamina';

describe('stamina forecast with the escapes (SPRINT_STAMINA_PROTOTYPE E1, E2)', () => {
  const holdFast: AbilityDto = makeAbility({
    id: 'hold_fast', apCost: 2, targeting: { kind: 'self' }, stamina: { cost: 0, isAttack: false, isEffort: false, restores: 4 },
  });
  const breakAway: AbilityDto = makeAbility({
    id: 'break_away', apCost: 2, targeting: { kind: 'self' }, move: { to: 'cell', maxCells: 4, usesMovementBudget: false },
    stamina: { cost: 0, isAttack: false, isEffort: true, restores: 0 },
  });
  const forecast = (current: number, ...queue: PlannedActionEntry[]) => forecastStamina(
    makeCombatant({ id: 'me', maxAp: 4, abilities: [holdFast, breakAway], stamina: makeStamina({ current }) }),
    queue, STAMINA_RULES, { melee_attack: 2, move: 1 })!;
  const attack = entry('melee_attack', { targetCombatantId: 'g' });
  const hold = entry('ability', { abilityId: 'hold_fast' });

  it('Hold Fast gives 4 back, never over the maximum, and its AP counts as rest', () => {
    expect(forecast(-2, hold)).toEqual({ before: -2, after: 2, recovered: 10, lostAttacks: 0 });
    expect(forecast(11, hold).after).toBe(12);
  });

  it('an attack after Hold Fast happens; one queued before it while Winded is lost, and the warning says so', () => {
    expect(forecast(-1, hold, attack)).toEqual({ before: -1, after: 0, recovered: 6, lostAttacks: 0 });
    const lost = forecast(-1, attack, hold);
    expect(lost.lostAttacks).toBe(1);
    expect(forecastWarning(lost, STAMINA_RULES)).toBe("You're Winded at first: 1 queued attack won't happen");
    expect(forecastWarning(forecast(-1, hold), STAMINA_RULES)).toBeNull();
  });

  it('Break Away is free, but its AP brings nothing back', () => {
    expect(forecast(5, entry('ability', { abilityId: 'break_away', targetCell: { x: 1, y: 1 } })))
      .toEqual({ before: 5, after: 5, recovered: 6, lostAttacks: 0 });
  });
});
