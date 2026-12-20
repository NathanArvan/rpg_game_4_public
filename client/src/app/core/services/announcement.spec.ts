import { makeAttack, makeHeal, makeReaction, makeRoll } from '../../testing/builders';
import { announceAttack, announceFalls, announceHeal, announceTrigger, announceWastedAbility, rollParts } from './announcement';

describe('announcement (the centre card)', () => {
  const hit = (extra = {}) => makeAttack({
    attackerName: 'Mira', targetName: 'Goblin', hit: true, damage: 6, targetNewHp: 4, roll: makeRoll({ d20: 14, accuracy: 3, targetDodge: 12 }), ...extra,
  });

  it('names who, the roll against the dodge, and the outcome', () => {
    expect(announceAttack(hit(), 'Power Strike')).toEqual({
      title: 'Mira → Goblin · Power Strike', roll: 'd20 14 + 3 accuracy = 17', vs: 'Dodge 12 = 12', outcome: 'HIT', detail: '6 damage', tone: 'hit',
    });
  });

  it('names every modifier: the roll and dodge totals include them', () => {
    const card = announceAttack(hit({
      roll: makeRoll({
        d20: 9, accuracy: 7, targetDodge: 17, heightAccuracy: 2, ambushAccuracy: 2, conditionAccuracy: -1, channelingAccuracy: 1,
        reactionDodge: 4, conditionDodge: 2, channelingDodge: 0,
      }),
      damage: 9, moveBonus: 3, channelingDamage: 2,
    }));
    expect(card.roll).toBe('d20 9 + 3 accuracy − 1 conditions + 1 Channeling + 2 high ground + 2 ambush = 16');
    expect(card.vs).toBe('Dodge 11 + 2 conditions + 4 Parry = 17');
    expect(card.detail).toBe('9 damage (4 roll + 3 charge + 2 Channeling)');
  });

  it('agrees with rollParts, which the round timeline uses too', () => {
    const parts = rollParts(makeRoll({ accuracy: 5, heightAccuracy: 2, targetDodge: 14, reactionDodge: 4 }));
    expect(parts.accuracy).toEqual([{ label: 'accuracy', value: 3 }, { label: 'high ground', value: 2 }]);
    expect(parts.dodge).toEqual([{ label: 'Dodge', value: 10 }, { label: 'Parry', value: 4 }]);
  });

  it('says MISS with no damage line', () => {
    const card = announceAttack(hit({ hit: false, damage: 0 }));
    expect(card.outcome).toBe('MISS');
    expect(card.tone).toBe('miss');
    expect(card.detail).toBeUndefined();
  });

  it('says why a wasted attack did nothing, with no roll', () => {
    expect(announceAttack(hit({ wasted: true, wastedReason: 'out_of_melee_reach', hit: false, roll: null })))
      .toEqual({ title: 'Mira → Goblin', outcome: 'out of reach', tone: 'wasted' });
  });

  it('keeps the fog: an unseen attacker, and a shot into the fog with no dodge or damage', () => {
    expect(announceAttack(hit({ attackerId: null, attackerName: null })).title).toBe('An unseen enemy → Goblin');
    const shot = announceAttack(hit({ targetId: null, targetName: null, roll: makeRoll({ d20: 12, accuracy: 2, targetDodge: 0 }) }));
    expect(shot).toEqual({ title: 'Mira → an unseen enemy', roll: 'd20 12 + 2 accuracy = 14', outcome: 'HIT', tone: 'hit' });
  });

  it('marks a finishing blow and an intercepted attack', () => {
    expect(announceAttack(hit({ finishingBlow: true, damage: 0 })).detail).toBe('Goblin is finished off');
    expect(announceAttack(hit({ interceptedFromId: 'x' })).detail).toBe('6 damage — intercepted');
  });

  it('announces heals, Channeling and getting back up', () => {
    expect(announceHeal(makeHeal({ healerName: 'Mira', targetName: 'Brakka', amount: 6 }), 'Mend'))
      .toEqual({ title: 'Mira → Brakka · Mend', outcome: '+6 HP', tone: 'heal' });
    expect(announceHeal(makeHeal({ healerName: 'Mira', targetName: 'Brakka', amount: 7, channelingHealing: 2, revived: true })).detail)
      .toBe('5 + 2 Channeling — back on their feet');
    expect(announceHeal(makeHeal({ healerName: 'Mira', targetName: 'Brakka', wastedReason: 'out_of_range' })).outcome).toBe('out of range');
  });

  it('announces a reaction by name, and a refused ability', () => {
    expect(announceTrigger(makeReaction({ reactorName: 'Kestrel', abilityName: 'Parry', feedText: 'Kestrel parries' })))
      .toEqual({ title: 'Kestrel', outcome: '⚡ PARRY', detail: 'Kestrel parries', tone: 'buff' });
    expect(announceWastedAbility('Zara', 'Power Strike', 'on_cooldown'))
      .toEqual({ title: 'Zara · Power Strike', outcome: 'on cooldown', tone: 'wasted' });
  });

  it('names everyone who falls at the end of the exchanges', () => {
    expect(announceFalls([{ name: 'Goblin', downed: false }]).outcome).toBe('Goblin falls');
    expect(announceFalls([{ name: 'Mira', downed: true }]).outcome).toBe('Mira goes down');
    expect(announceFalls([{ name: 'Mira', downed: true }, { name: 'Brakka', downed: true }]).outcome).toBe('Mira and Brakka go down');
    expect(announceFalls([{ name: 'A', downed: false }, { name: 'B', downed: true }, { name: 'C', downed: false }]).outcome).toBe('A, B and C fall');
  });
});
