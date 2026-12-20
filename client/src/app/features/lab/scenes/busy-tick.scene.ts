import { CombatantDto } from '../../../contracts/hub-contracts.generated';
import {
  makeAbilityUse, makeCombatantDto, makeHeal, makePayload, makeReaction, makeRoll, makeTick, makeWatching,
} from '../../../testing/builders';
import { LabScene } from './scene.model';
import { planningRowsFor, scriptFor } from './scene-helpers';

const CAST: CombatantDto[] = [
  makeCombatantDto({ id: 'zara', userId: 'lab-player', characterName: 'Zara Forge', profileId: 'bruiser', profileName: 'Bruiser', maxHp: 14, currentHp: 6 }),
  makeCombatantDto({ id: 'mira', userId: 'lab-player', characterName: 'Mira', profileId: 'skirmisher', profileName: 'Skirmisher', maxHp: 10, currentHp: 10 }),
  makeCombatantDto({ id: 'kestrel', userId: 'lab-player', characterName: 'Kestrel', profileId: 'scout', profileName: 'Scout', maxHp: 10, currentHp: 10 }),
  makeCombatantDto({ id: 'g1', userId: 'lab-gm', characterName: 'Goblin 1', combatantType: 'monster', isAiControlled: true, profileId: 'grunt', profileName: 'Grunt', maxHp: 10, currentHp: 3 }),
  makeCombatantDto({ id: 'g2', userId: 'lab-gm', characterName: 'Goblin 2', combatantType: 'monster', isAiControlled: true, profileId: 'grunt', profileName: 'Grunt' }),
  makeCombatantDto({ id: 'ogre', userId: 'lab-gm', characterName: 'Ogre', combatantType: 'monster', isAiControlled: true, profileId: 'brute', profileName: 'Brute', maxHp: 20, currentHp: 20 }),
];
const { names, queue, walk, strike } = scriptFor(CAST);

const PARRY = 'Zara Forge parries (+4 Dodge against melee this tick)';
const SHOT = "Kestrel's shot at Goblin 1 hits for 4 damage (HP: 3 → 0) — Goblin 1 is defeated!";
const STAB = 'Goblin 1 hits Mira for 3 damage (HP: 10 → 2)';
const CLEAVE_ZARA = "Ogre's Cleave misses Zara Forge";
const CLEAVE_MIRA = "Ogre's Cleave hits Mira for 5 damage (HP: 10 → 2)";
const REACH = "Goblin 2's attack on Kestrel fails — out of reach";
const MEND = "Mira's Mend heals Zara Forge for 5 (HP: 6 → 11)";

/**
 * A busy tick (UX_NOTES "Busy rounds are hard to follow"): six combatants, one tick, everything at once in the rules.
 * Playback takes it one exchange at a time: Zara's Parry, Kestrel's killing shot, the Goblin she dropped still stabbing
 * Mira (staggered: the tick is simultaneous), the Ogre's Cleave on two targets (the Parry turns one into a miss), an
 * attack wasted out of reach, and Mira's Mend; then the Goblin falls.
 */
export const BUSY_TICK: LabScene = {
  id: 'busy-tick',
  title: 'Busy tick (one exchange at a time)',
  kind: 'round',
  summary: "Six combatants in one tick: a Parry, a kill whose victim still strikes back, a two-target Cleave, a wasted attack and a heal.",
  lookFor: [
    'Can you tell who is attacking whom in each exchange (lit vs dimmed, gold and red rings)?',
    "Is the card readable in time: the roll, every modifier (the Parry's +4), the outcome?",
    'Does HP run down hit by hit, and does Goblin 1 read as "down but still swinging" until the tick ends?',
    'Does the log line arrive after the card, in the same order?',
    'Compare where the card sits: &compare=announcement. Try pauses: &timing=announceMs:1800,betweenMs:700.',
  ],
  map: { width: 12, height: 8 },
  combatants: CAST,
  planning: planningRowsFor(CAST),
  positions: { zara: { x: 5, y: 3 }, mira: { x: 5, y: 4 }, kestrel: { x: 2, y: 1 }, g1: { x: 4, y: 5 }, g2: { x: 9, y: 1 }, ogre: { x: 6, y: 4 } },
  roundNumber: 2,
  viewers: { player: 'lab-player', gm: 'lab-gm' },
  resolution: makePayload({
    newRoundNumber: 3,
    defeatedCombatantIds: ['g1'],
    updatedCombatants: planningRowsFor(CAST, {
      zara: { currentHp: 11 }, mira: { currentHp: 2 },
      g1: { currentHp: 0, isDefeated: true, status: 'dead' }, g2: { movementRange: 5 },
    }),
    queues: [
      queue('zara', 4, { type: 'ability', apCost: 1, abilityId: 'parry' }),
      queue('mira', 4, { type: 'ability', apCost: 2, abilityId: 'mend', targetCombatantId: 'zara' }),
      queue('kestrel', 5, { type: 'ranged_attack', apCost: 2, targetCombatantId: 'g1' }),
      queue('g1', 4, { type: 'melee_attack', apCost: 2, targetCombatantId: 'mira' }),
      queue('g2', 4, { type: 'melee_attack', apCost: 2, targetCombatantId: 'kestrel' }),
      queue('ogre', 4, { type: 'ability', apCost: 3, abilityId: 'cleave' }),
    ],
    ticks: [makeTick({
      tickIndex: 0,
      watching: [makeWatching({ combatantId: 'zara', combatantName: names['zara'], abilityId: 'parry', abilityName: 'Parry', feedText: 'Zara Forge readies Parry' })],
      movements: [walk('g2', [9, 1], [8, 1], [7, 1])],
      reactions: [makeReaction({
        reactorId: 'zara', reactorName: names['zara'], triggerId: 'ogre', triggerName: names['ogre'], kind: 'prepared',
        abilityId: 'parry', abilityName: 'Parry', step: 0, attack: null, feedText: PARRY,
      })],
      abilityUses: [
        makeAbilityUse({ combatantId: 'ogre', combatantName: names['ogre'], abilityId: 'cleave', abilityName: 'Cleave', targetIds: ['zara', 'mira'] }),
        makeAbilityUse({ combatantId: 'mira', combatantName: names['mira'], abilityId: 'mend', abilityName: 'Mend', targetIds: ['zara'] }),
      ],
      attacks: [
        strike('kestrel', 'g1', {
          attackType: 'ranged_attack', hit: true, damage: 4, targetNewHp: 0, targetDefeated: true, targetStatus: 'dead', feedText: SHOT,
          roll: makeRoll({ d20: 13, accuracy: 3, targetDodge: 11, heightAccuracy: 0 }),
        }),
        strike('g1', 'mira', { hit: true, damage: 3, targetNewHp: 2, feedText: STAB, roll: makeRoll({ d20: 15, accuracy: 2, targetDodge: 12 }) }),
        strike('ogre', 'zara', {
          abilityId: 'cleave', hit: false, damage: 0, targetNewHp: 11, feedText: CLEAVE_ZARA,
          roll: makeRoll({ d20: 12, accuracy: 3, targetDodge: 17, reactionDodge: 4 }),
        }),
        strike('ogre', 'mira', {
          abilityId: 'cleave', hit: true, damage: 5, targetNewHp: 2, feedText: CLEAVE_MIRA,
          roll: makeRoll({ d20: 16, accuracy: 3, targetDodge: 12 }),
        }),
        strike('g2', 'kestrel', { wasted: true, wastedReason: 'out_of_melee_reach', hit: false, targetNewHp: 10, feedText: REACH, roll: null }),
      ],
      heals: [makeHeal({
        healerId: 'mira', healerName: names['mira'], targetId: 'zara', targetName: names['zara'], abilityId: 'mend',
        amount: 5, targetNewHp: 11, feedText: MEND,
      })],
    })],
  }),
};
