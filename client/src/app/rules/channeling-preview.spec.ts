import { makeAbility, makeLeyAffinity, makeLeyPoint } from '../testing/builders';
import {
  CHANNELING_ID, abilityChannelingNotes, channeledTriggers, channelingBudgetNote, channelingChip, channelingLine,
  describeAffinityBonus, leyCellDescription, leyCellName, powerFor, withBonus,
} from './channeling-preview';
import { LeyCell } from './ley-field';

describe('channeling preview (3M.5, SPRINT_3M M16–M18)', () => {
  const heart: LeyCell = { power: 3, aspects: [], points: [makeLeyPoint({ id: 'heart' })] };
  const forge: LeyCell = { power: 2, aspects: [{ name: 'flame', power: 2 }], points: [makeLeyPoint({ id: 'forge', power: 2, aspect: 'flame' })] };
  const grove: LeyCell = {
    power: 2, aspects: [{ name: 'life', power: 2 }, { name: 'water', power: 1 }],
    points: [makeLeyPoint({ id: 'grove', power: 2, aspect: 'life' }), makeLeyPoint({ id: 'stream', power: 1, aspect: 'water' })],
  };
  const ravager = makeLeyAffinity();
  const marksman = makeLeyAffinity({ id: 'marksman', name: 'Marksman', perPower: { accuracy: 1, attackKind: 'ranged' } });
  const warden = makeLeyAffinity({ id: 'warden', name: 'Warden', perPower: { dodge: 1 } });
  const adept = makeLeyAffinity({ id: 'adept', name: 'Adept', cooldownReduction: 1 });
  const strider = makeLeyAffinity({ id: 'strider', name: 'Strider', perPower: { movement: 1 } });
  const firebolt = makeAbility({
    id: 'firebolt', name: 'Firebolt', tags: ['flame', 'ranged'],
    channeled: { minPower: 3, aspect: 'flame', description: 'On flame ley energy of power 3+: Burning for 2 more rounds', appliesConditions: [] },
  });

  it('counts an aspect one power higher for a matching ability, up to 4', () => {
    expect(powerFor(forge)).toBe(2);
    expect(powerFor(forge, firebolt)).toBe(3);
    expect(powerFor({ ...forge, power: 3, aspects: [{ name: 'flame', power: 3 }] }, firebolt)).toBe(4);
    expect(powerFor(heart, firebolt)).toBe(3); // raw: no aspect to match
  });

  it('adds a combatant\'s power bonus only while Channeling, up to 4 (H2.1, SPRINT_H2_1 T7: Ley-Touched)', () => {
    expect(withBonus(0, 1)).toBe(0);
    expect(withBonus(2, 1)).toBe(3);
    expect(withBonus(4, 1)).toBe(4);
    expect(powerFor(forge, firebolt, 1)).toBe(4); // flame 2 → 3 for Firebolt → 4 Ley-Touched
    expect(channeledTriggers(firebolt, { ...forge, power: 1, aspects: [{ name: 'flame', power: 1 }] }, 1)).toBeTrue(); // 1 → 2 → 3
    expect(channelingLine(heart, [ravager], 1)).toBe('⚡ Channeling Heart (Ravager): +4 melee damage');
    expect(channelingBudgetNote(heart, [strider], 'movement', 1)).toBe('+4 Channeling');
    expect(channelingChip(heart, [ravager], 1)!.condition.description).toContain('+4 melee damage');
  });

  it('triggers channeled effects only at the power and aspect they need', () => {
    expect(channeledTriggers(firebolt, forge)).toBeTrue();       // flame 2 counts 3 for Firebolt
    expect(channeledTriggers(firebolt, heart)).toBeFalse();      // power 3, but no flame
    expect(channeledTriggers(firebolt, { ...forge, aspects: [{ name: 'flame', power: 1 }], power: 1 })).toBeFalse();
    expect(channeledTriggers(firebolt, undefined)).toBeFalse();
  });

  it('describes affinities × power, summing what changes the same thing and capping cooldowns at 2', () => {
    expect(describeAffinityBonus([ravager], 3)).toEqual(['+3 melee damage']);
    expect(describeAffinityBonus([marksman, warden], 2)).toEqual(['+2 ranged accuracy', '+2 Dodge']);
    expect(describeAffinityBonus([ravager, makeLeyAffinity({ id: 'brute', name: 'Brute', perPower: { damageDealt: 1, attackKind: 'melee' } })], 2))
      .toEqual(['+4 melee damage']);
    expect(describeAffinityBonus([adept], 3)).toEqual(['-2 rounds off cooldowns']);
    expect(describeAffinityBonus([ravager], 0)).toEqual([]);
  });

  it('names and describes a ley cell, saying when an opposed aspect overwhelms one', () => {
    expect(leyCellName(grove)).toBe('Grove + Stream');
    expect(leyCellDescription(heart)).toBe('Heart — raw ley energy, power 3');
    expect(leyCellDescription(grove)).toBe('Grove — life, power 2 · Stream — water, power 1');
    const overwhelmed: LeyCell = { ...grove, aspects: [{ name: 'life', power: 2 }],
      points: [grove.points[0], makeLeyPoint({ id: 'barrow', power: 1, aspect: 'death' })] };
    expect(leyCellDescription(overwhelmed)).toContain('Barrow — death, power 1 (overwhelmed here)');
  });

  it('writes the action bar line for where the queue ends', () => {
    expect(channelingLine(heart, [ravager])).toBe('⚡ Channeling Heart (Ravager): +3 melee damage');
    expect(channelingLine(heart, [])).toBe('⚡ On Heart — no ley affinities, no bonus');
    expect(channelingLine(undefined, [ravager])).toBeNull();
  });

  it("adds the ability's bonus and channeled effect to its tooltip", () => {
    const notes = abilityChannelingNotes(firebolt, forge, [marksman]);
    expect(notes).toEqual([
      '⚡ Channeling Forge (power 3 for its aspect): +3 ranged accuracy',
      '⚡ Channeled: On flame ley energy of power 3+: Burning for 2 more rounds',
    ]);
    expect(abilityChannelingNotes(firebolt, heart, [])).toEqual(['⚡ On flame ley energy of power 3+: Burning for 2 more rounds (not here)']);
    expect(abilityChannelingNotes(makeAbility(), undefined, [ravager])).toEqual([]);
  });

  it("names Channeling's share of a budget", () => {
    expect(channelingBudgetNote(forge, [strider], 'movement')).toBe('+2 Channeling');
    expect(channelingBudgetNote(forge, [strider], 'ap')).toBe('');
    expect(channelingBudgetNote(undefined, [strider], 'movement')).toBe('');
  });

  it('builds a Channeling chip only on a ley cell with affinities', () => {
    const chip = channelingChip(heart, [ravager, warden])!;
    expect(chip.condition.id).toBe(CHANNELING_ID);
    expect(chip.condition.name).toBe('Channeling: Ravager, Warden');
    expect(chip.condition.description).toContain('+3 melee damage, +3 Dodge');
    expect(channelingChip(heart, [])).toBeNull();
    expect(channelingChip(undefined, [ravager])).toBeNull();
  });
});
