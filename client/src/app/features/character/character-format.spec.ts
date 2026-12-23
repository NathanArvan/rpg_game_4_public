import { CharacterSummary } from '../../state/character/character.model';
import {
  abilityTooltip, characterTitle, hpLabel, hpPercent, injuryLabel, needsRest, profileNumbers, signed, traitLine,
} from './character-format';

describe('character-format', () => {
  const mira = (overrides: Partial<CharacterSummary> = {}): CharacterSummary => ({
    id: 'm', name: 'Mira', classId: 'ranger', className: 'Ranger', level: 1, xp: 0, choices: {},
    injuries: 0, maxHp: 14, uninjuredMaxHp: 14, currentHp: 14, traits: [], activeEncounterId: null, ...overrides,
  });

  it('signs bonuses with a real minus', () => {
    expect([signed(2), signed(-2), signed(0), signed(undefined)]).toEqual(['+2', '−2', '+0', '+0']);
  });

  it('puts a profile on one line', () => {
    expect(profileNumbers({
      maxHp: 24, maxAp: 4, movementRange: 4, dodge: 10, meleeAccuracy: 1, rangedAccuracy: -2, baseDamage: 'd6',
    })).toBe('24 HP · 4 AP · move 4 · dodge 10 · melee +1 · ranged −2 · d6');
    expect(profileNumbers(undefined)).toBe('');
  });

  it('describes abilities and traits', () => {
    expect(abilityTooltip({ name: 'Volley', apCost: 4, cooldown: 3, description: 'Up to three enemies.' }))
      .toBe('Volley — 4 AP, cooldown 3. Up to three enemies.');
    expect(abilityTooltip({ name: 'Hide', apCost: 1, cooldown: 0, description: 'Vanish.' })).toBe('Hide — 1 AP. Vanish.');
    const sentinel = { name: 'Sentinel', description: '+1 melee accuracy.', standIn: true };
    expect(traitLine(sentinel)).toBe('Sentinel: +1 melee accuracy.');
    expect(traitLine(sentinel, true)).toBe('Sentinel: +1 melee accuracy. [stand-in]');
  });

  it('labels a character, its HP and its injuries', () => {
    const hurt = mira({ currentHp: 6, maxHp: 12, injuries: 2, uninjuredMaxHp: 14 });
    expect(characterTitle(hurt)).toBe('Mira — Ranger 1');
    expect(hpLabel(hurt)).toBe('6 / 12');
    expect(hpPercent(hurt)).toBe(50);
    expect(injuryLabel(hurt)).toBe('🩹 2 (−2 max HP)');
    expect(injuryLabel(mira())).toBe('');
  });

  it('offers a rest only when it would help', () => {
    expect(needsRest(mira())).toBeFalse();
    expect(needsRest(mira({ currentHp: 13 }))).toBeTrue();
    expect(needsRest(mira({ injuries: 1, maxHp: 13 , currentHp: 13 }))).toBeTrue();
  });
});
