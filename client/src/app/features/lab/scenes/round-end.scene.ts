import { CombatantDto } from '../../../contracts/hub-contracts.generated';
import {
  makeAbilityUse, makeActiveCondition, makeBleedout, makeCombatantDto, makeConditionResult, makeEffect, makeExpiredCondition, makeHide,
  makePayload, makePeriodic, makeSpotted, makeTick,
} from '../../../testing/builders';
import { LabScene } from './scene.model';
import { planningRowsFor, scriptFor } from './scene-helpers';

const CAST: CombatantDto[] = [
  makeCombatantDto({ id: 'zara', userId: 'lab-player', characterName: 'Zara Forge', profileId: 'bruiser', profileName: 'Bruiser', maxHp: 14, currentHp: 12 }),
  makeCombatantDto({ id: 'mira', userId: 'lab-player', characterName: 'Mira', profileId: 'skirmisher', profileName: 'Skirmisher', maxHp: 10, currentHp: 0 }),
  makeCombatantDto({ id: 'kestrel', userId: 'lab-player', characterName: 'Kestrel', profileId: 'scout', profileName: 'Scout', maxHp: 10, currentHp: 10 }),
  makeCombatantDto({ id: 'brakka', userId: 'lab-player', characterName: 'Brakka', profileId: 'brute', profileName: 'Brute', maxHp: 16, currentHp: 0 }),
  makeCombatantDto({ id: 'ogre', userId: 'lab-gm', characterName: 'Ogre', combatantType: 'monster', isAiControlled: true, profileId: 'brute', profileName: 'Brute', maxHp: 20, currentHp: 9 }),
  makeCombatantDto({ id: 'goblin', userId: 'lab-gm', characterName: 'Goblin', combatantType: 'monster', isAiControlled: true, profileId: 'grunt', profileName: 'Grunt' }),
];
const { names, queue, defends } = scriptFor(CAST);

const BURNING = makeActiveCondition({ condition: { id: 'burning', name: 'Burning', harmful: true }, roundsLeft: 0 });
const MARKED = makeActiveCondition({ condition: { id: 'marked', name: 'Marked', harmful: true }, roundsLeft: 0 });

/**
 * The rest of a round after the attacks, in the spotlight (UX_NOTES "Busy rounds are hard to follow"): Zara's Battle Cry
 * on two allies (one card for both), Zara stabilizing Mira, Kestrel hiding and the Goblin spotting her, then the end of
 * the round: the Ogre burning, Brakka bleeding out, and Marked wearing off the Goblin.
 */
export const ROUND_END: LabScene = {
  id: 'round-end',
  title: 'Effects and the end of the round',
  kind: 'round',
  summary: 'A two-target Battle Cry, a Stabilize, a Hide and a spot, then Burning, a bleedout and a condition wearing off.',
  lookFor: [
    'Does one card for the Battle Cry read well with both allies lit?',
    'Is the spot roll (d20 + Perception against 15) clear?',
    'Do the end-of-round cards (Burning, bleeding out, wearing off) read as one closing sequence?',
  ],
  map: { width: 10, height: 7 },
  combatants: CAST,
  planning: planningRowsFor(CAST, {
    mira: { isDefeated: true, status: 'downed', bleedoutRoundsLeft: 2 },
    brakka: { isDefeated: true, status: 'downed', bleedoutRoundsLeft: 2 },
    ogre: { conditions: [BURNING] },
    goblin: { conditions: [MARKED] },
  }),
  positions: { zara: { x: 3, y: 3 }, mira: { x: 4, y: 3 }, kestrel: { x: 2, y: 1 }, brakka: { x: 1, y: 5 }, ogre: { x: 7, y: 4 }, goblin: { x: 6, y: 1 } },
  roundNumber: 3,
  viewers: { player: 'lab-player', gm: 'lab-gm' },
  resolution: makePayload({
    newRoundNumber: 4,
    updatedCombatants: planningRowsFor(CAST, {
      mira: { isDefeated: true, status: 'stable' },
      brakka: { isDefeated: true, status: 'downed', bleedoutRoundsLeft: 1 },
      ogre: { currentHp: 6, conditions: [] },
      goblin: { conditions: [] },
    }),
    queues: [
      queue('zara', 4, { type: 'ability', apCost: 1, abilityId: 'battle_cry' }, { type: 'stabilize', apCost: 2, targetCombatantId: 'mira' }),
      queue('kestrel', 5, { type: 'ability', apCost: 1, abilityId: 'hide' }),
      queue('ogre', 4, { type: 'defend', apCost: 1 }),
      queue('goblin', 4, { type: 'defend', apCost: 1 }),
    ],
    ticks: [
      makeTick({
        tickIndex: 0,
        effects: [defends('ogre'), defends('goblin')],
        abilityUses: [
          makeAbilityUse({ combatantId: 'zara', combatantName: names['zara'], abilityId: 'battle_cry', abilityName: 'Battle Cry' }),
          makeAbilityUse({ combatantId: 'kestrel', combatantName: names['kestrel'], abilityId: 'hide', abilityName: 'Hide' }),
        ],
        conditions: ['zara', 'kestrel'].map(target => makeConditionResult({
          sourceId: 'zara', sourceName: names['zara'], targetId: target, targetName: names[target], conditionId: 'emboldened',
          conditionName: 'Emboldened', harmful: false, abilityId: 'battle_cry', roundsLeft: 1,
          feedText: `Zara Forge's Battle Cry: ${names[target]} is Emboldened until the end of next round`,
        })),
        hides: [makeHide({ combatantId: 'kestrel', combatantName: names['kestrel'], success: true, feedText: 'Kestrel hides' })],
        spotted: [makeSpotted({
          hiddenId: 'kestrel', hiddenName: names['kestrel'], spotterId: 'goblin', spotterName: names['goblin'], automatic: false,
          roll: 14, perception: 1, feedText: 'Goblin spots Kestrel! (d20 14 + 1 = 15)',
        })],
      }),
      makeTick({
        tickIndex: 1,
        effects: [makeEffect({ combatantId: 'zara', effectType: 'stabilize', description: 'Zara Forge stabilizes Mira', targetCombatantId: 'mira' })],
      }),
    ],
    periodic: [makePeriodic({
      combatantId: 'ogre', combatantName: names['ogre'], amount: 3, newHp: 6, feedText: 'Ogre takes 3 damage from Burning (HP: 9 → 6)',
    })],
    endOfRound: [makeBleedout({ combatantId: 'brakka', combatantName: names['brakka'], roundsLeft: 1, feedText: 'Brakka is bleeding out — 1 round left' })],
    expiredConditions: [
      makeExpiredCondition({ combatantId: 'ogre', combatantName: names['ogre'], conditionId: 'burning', conditionName: 'Burning', feedText: 'Ogre is no longer Burning' }),
      makeExpiredCondition({ combatantId: 'goblin', combatantName: names['goblin'], conditionId: 'marked', conditionName: 'Marked', feedText: 'Goblin is no longer Marked' }),
    ],
  }),
};
