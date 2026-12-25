import {
  makeAttack, makeBleedout, makeCallOut, makeConditionResult, makeExpiredCondition, makeHeal, makeHide, makePeriodic, makeReaction,
  makeRoll, makeSpotted,
} from '../../testing/builders';
import {
  announceAttack, announceBleedout, announceCallOut, announceConditions, announceExpiries, announceFalls, announceHeal, announceHide,
  announceMultiAttack, announcePeriodic, announceReaction, announceSpotted, announceStabilize, announceTrigger, announceWastedAbility, rollParts,
} from './announcement';

describe('announcement (the centre card)', () => {
  const hit = (extra = {}) => makeAttack({
    attackerName: 'Mira', targetName: 'Goblin', hit: true, damage: 6, targetNewHp: 4, roll: makeRoll({ d20: 14, accuracy: 3, targetDodge: 12 }), ...extra,
  });

  it('names who, the roll against the dodge, and the outcome', () => {
    expect(announceAttack(hit(), 'Power Strike')).toEqual({
      title: 'Mira → Goblin · Power Strike', roll: 'd20 14 + 3 accuracy = 17', vs: 'Dodge 12 = 12', outcome: 'HIT', detail: '6 damage', tone: 'hit',
    });
  });

  it('puts every target of a multi-target attack on one card, a column each, the outcome counted', () => {
    const miss = makeAttack({ attackerName: 'Mira', targetName: 'Orc', hit: false, roll: makeRoll({ d20: 3, accuracy: 3, targetDodge: 12 }) });
    expect(announceMultiAttack([hit(), miss], 'Twin Shot')).toEqual({
      title: 'Mira → Goblin, Orc · Twin Shot', outcome: '1 HIT · 1 MISS', tone: 'hit',
      targets: [
        { name: 'Goblin', outcome: 'HIT', roll: 'd20 14 + 3 accuracy = 17', vs: 'Dodge 12 = 12', detail: '6 damage', tone: 'hit' },
        { name: 'Orc', outcome: 'MISS', roll: 'd20 3 + 3 accuracy = 6', vs: 'Dodge 12 = 12', tone: 'miss' },
      ],
    });
    expect(announceMultiAttack([hit(), hit({ targetName: 'Orc' })]).outcome).toBe('2 HITS');
    expect(announceMultiAttack([miss, miss]).tone).toBe('miss');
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

  it('names class traits as the feed does (H2.1, SPRINT_H2_1 T4)', () => {
    const card = announceAttack(hit({
      roll: makeRoll({ d20: 9, accuracy: 4, targetDodge: 11, traitAccuracy: 1, traitAccuracyName: 'Sentinel', traitDodge: 1, traitDodgeName: 'traits' }),
      damage: 4, traitDamage: -1, traitDamageName: 'Last Stand',
    }));
    expect(card.roll).toBe('d20 9 + 3 accuracy + 1 Sentinel = 13');
    expect(card.vs).toBe('Dodge 10 + 1 traits = 11');
    expect(card.detail).toBe('4 damage (5 roll − 1 Last Stand)');
  });

  it('names the Ambusher\'s extra damage from hiding (H2.1, SPRINT_H2_1 T8)', () => {
    const card = announceAttack(hit({
      roll: makeRoll({ d20: 4, accuracy: 6, targetDodge: 10, ambushAccuracy: 4 }), damage: 5, ambushDamage: 2,
    }));
    expect(card.roll).toBe('d20 4 + 2 accuracy + 4 ambush = 10');
    expect(card.detail).toBe('5 damage (3 roll + 2 ambush)');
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

  describe('the rest of the round (reactions, effects, end of round)', () => {
    it('reads a reaction mid-move as an attack under its name', () => {
      const attack = makeAttack({ attackerName: 'Brute', targetName: 'Mira', hit: true, damage: 4, roll: makeRoll({ d20: 12, accuracy: 2, targetDodge: 11 }) });
      expect(announceReaction(makeReaction({ kind: 'opportunity', attack })).title).toBe('Brute → Mira · Opportunity attack');
      expect(announceReaction(makeReaction({ kind: 'prepared', abilityName: 'Brace', attack })).title).toBe('Brute → Mira · Brace');
    });

    it("puts one ability's conditions on one card: who, for how long, and who resisted", () => {
      const mark = makeConditionResult({ sourceName: 'Kestrel', targetName: 'Goblin', conditionName: 'Marked', roundsLeft: 1 });
      expect(announceConditions([mark], 'Mark')).toEqual({
        title: 'Kestrel → Goblin · Mark', outcome: 'MARKED', detail: 'until end of next round', tone: 'debuff',
      });
      const cry = (target: string, result = 'applied') => makeConditionResult({
        sourceId: 'z', sourceName: 'Zara', targetId: target, targetName: target, conditionName: 'Blessed', harmful: false, result,
      });
      expect(announceConditions([cry('Mira'), cry('Kestrel')], 'Battle Cry'))
        .toEqual({ title: 'Zara · Battle Cry', outcome: 'BLESSED', detail: 'Mira, Kestrel until end of next round', tone: 'buff' });
      expect(announceConditions([makeConditionResult({ targetName: 'Ogre', result: 'resisted' })]).outcome).toBe('RESISTED');
      expect(announceConditions([makeConditionResult({ result: 'wasted', wastedReason: 'out_of_range' })]))
        .toEqual(jasmine.objectContaining({ outcome: 'out of range', tone: 'wasted' }));
    });

    it('announces Stabilize, Call Out, Hide and a spot', () => {
      expect(announceStabilize('Knight stabilizes Archer', null).outcome).toBe('STABILIZED');
      expect(announceStabilize('Knight can\'t stabilize Archer', 'out_of_melee_reach').tone).toBe('wasted');
      expect(announceCallOut(makeCallOut({ callerName: 'Kestrel' }))).toEqual({
        title: 'Kestrel calls out', outcome: '📣 CALL OUT', detail: 'b at (3, 4)', tone: 'buff',
      });
      expect(announceHide(makeHide({ combatantName: 'Kestrel', success: true })).outcome).toBe('🫥 HIDDEN');
      expect(announceHide(makeHide({ combatantName: 'Kestrel', success: false, seenByName: 'Goblin' })).detail).toBe('Goblin is watching');
      expect(announceSpotted(makeSpotted({ spotterName: 'Goblin', hiddenName: 'Kestrel', automatic: false, roll: 13, perception: 3 })))
        .toEqual({ title: 'Goblin spots Kestrel', outcome: '❗ SPOTTED', roll: 'd20 13 + 3 Perception = 16', vs: 'Spot 15', tone: 'hit' });
      expect(announceSpotted(makeSpotted({ spotterId: null, spotterName: null, hiddenName: 'Kestrel' })).title).toBe('Kestrel is spotted');
    });

    it('nets periodic effects per combatant, and names bleedout and what wears off', () => {
      const burn = makePeriodic({ combatantName: 'Ogre', amount: 3, newHp: 8 });
      const regen = makePeriodic({ combatantName: 'Ogre', conditionName: 'Regenerating', kind: 'heal', amount: 1, newHp: 9 });
      expect(announcePeriodic([burn, regen], 11)).toEqual({
        title: 'Ogre · Burning, Regenerating', outcome: '-2 HP', detail: 'Burning -3 · Regenerating +1', tone: 'hit',
      });
      expect(announceBleedout(makeBleedout({ combatantName: 'Mira', roundsLeft: 1 })).detail).toBe('1 round left to stabilize or heal them');
      expect(announceBleedout(makeBleedout({ combatantName: 'Mira', roundsLeft: 0, died: true })).outcome).toBe('BLED OUT');
      expect(announceExpiries([makeExpiredCondition({ combatantName: 'Goblin', conditionName: 'Marked' })]).detail).toBe('Goblin: Marked');
    });
  });

  it('names a block and a dodge, and what they cost (SPRINT_STAMINA_PROTOTYPE P6)', () => {
    const blocked = announceAttack(makeAttack({
      defended: 'blocked', damage: 1, damageAbsorbed: 3, staminaDamage: 1, roll: makeRoll({ d20: 11, accuracy: 0, targetDodge: 15 }),
    }));
    expect(blocked).toEqual(jasmine.objectContaining({ outcome: 'BLOCKED', vs: 'Defence 15 = 15', detail: '1 damage (4 roll − 3 blocked), −1 stamina' }));
    const dodged = announceAttack(makeAttack({ defended: 'dodged', staminaDamage: 2 }));
    expect(dodged).toEqual(jasmine.objectContaining({ outcome: 'DODGED', detail: '−2 stamina', tone: 'miss' }));
  });
});
