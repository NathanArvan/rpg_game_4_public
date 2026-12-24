import { CombatantDto } from '../../../contracts/hub-contracts.generated';
import {
  diceStats, makeActionStats as action, makeBattleCombatant, makeBattleReport, makeCharacterResult, makeCombatantDto,
} from '../../../testing/builders';
import { BattleReport, BattleRound } from '../../battles/battle.model';
import { LabScene } from './scene.model';
import { planningRowsFor } from './scene-helpers';

/** Per round: [damage dealt, damage taken, healing done, falls] by combatant. The totals below add up to it (scenes.spec.ts). */
const ROUNDS: Record<string, [number, number, number, number]>[] = [
  { kestrel: [6, 2, 0, 0], bram: [0, 7, 0, 0], mira: [0, 0, 0, 0], goblin: [3, 6, 0, 0], archer: [4, 0, 0, 0], shaman: [0, 0, 0, 0], ogre: [0, 0, 0, 0], unseen: [2, 0, 0, 0] },
  { kestrel: [5, 0, 0, 0], bram: [7, 12, 0, 0], mira: [0, 3, 5, 0], goblin: [2, 4, 0, 1], archer: [0, 8, 0, 0], shaman: [5, 0, 0, 0], ogre: [8, 0, 0, 0], unseen: [0, 0, 0, 0] },
  { kestrel: [8, 1, 0, 0], bram: [4, 15, 0, 1], mira: [3, 0, 0, 0], goblin: [0, 0, 0, 0], archer: [7, 4, 0, 1], shaman: [0, 0, 0, 0], ogre: [9, 11, 0, 0], unseen: [0, 0, 0, 0] },
  { kestrel: [9, 2, 0, 0], bram: [0, 0, 0, 0], mira: [5, 0, 7, 0], goblin: [0, 0, 0, 0], archer: [0, 0, 0, 0], shaman: [2, 10, 0, 1], ogre: [0, 4, 0, 0], unseen: [0, 0, 0, 0] },
  { kestrel: [10, 0, 0, 0], bram: [5, 0, 0, 0], mira: [2, 3, 0, 0], goblin: [0, 0, 0, 0], archer: [0, 0, 0, 0], shaman: [0, 0, 0, 0], ogre: [3, 13, 0, 1], unseen: [0, 4, 0, 0] },
];

const roundDetails: BattleRound[] = ROUNDS.map((round, i) => ({
  roundNumber: i + 1,
  combatants: Object.entries(round).map(([id, [damageDealt, damageTaken, healingDone, falls]]) => ({ id, damageDealt, damageTaken, healingDone, falls })),
}));

const PARTY = [
  makeBattleCombatant({
    id: 'kestrel', name: 'Kestrel', isMine: true, profileId: 'ranger', profileName: 'Ranger 3', startHp: 20, endHp: 15, maxHp: 20,
    insights: [{ rule: 'decisive_modifier', tone: 'good', text: 'High ground turned 2 misses into hits.' }],
    stats: {
      ...diceStats(14, 9, 17, 3, 12, 18, 11, 20, 6, 15), hits: 7, expectedHits: 6.1, damageDealt: 38, overkill: 3, biggestHit: 9, fallsCaused: 4,
      attacksWasted: [{ reason: 'no_line_of_sight', count: 1 }],
      attacksAgainst: 6, missesAgainst: 4, expectedHitsAgainst: 2.4, damageTaken: 5,
      apAvailable: 20, apSpent: 18, apWasted: 2, cellsMoved: 11, roundsStanding: 5, reactionsPrepared: 1, reactionsFired: 1,
      actions: [
        action({ id: 'twin_shot', name: 'Twin Shot', uses: 3, rolled: 6, hits: 4, damage: 20 }),
        action({ id: 'ranged_attack', name: 'Ranged attack', uses: 5, rolled: 4, hits: 3, wasted: 1, damage: 18 }),
      ],
      swings: [{ modifier: 'high_ground', hitsGained: 2, hitsLost: 0, hitsAvoided: 0, hitsSuffered: 0 }],
    },
  }),
  makeBattleCombatant({
    id: 'bram', name: 'Bram', profileId: 'vanguard', profileName: 'Vanguard 3', startHp: 29, endHp: 7, maxHp: 29,
    insights: [
      { rule: 'provoked_attacks', tone: 'bad', text: 'Provoked 2 opportunity attacks, for 5 damage.' },
      { rule: 'unused_ability', tone: 'neutral', text: 'Never used Cleave in 4 rounds.' },
    ],
    stats: {
      ...diceStats(8, 13, 2, 16, 11, 5, 19), hits: 3, expectedHits: 3.9, damageDealt: 16, biggestHit: 7, fallsCaused: 1,
      attacksAgainst: 9, missesAgainst: 2, expectedHitsAgainst: 4.9, damageTaken: 34, falls: 1, healingReceived: 12,
      attacksIntercepted: 1, damageIntercepted: 5,
      apAvailable: 16, apSpent: 16, cellsMoved: 6, roundsStanding: 4, opportunityAttacksMade: 1, opportunityAttacksProvoked: 2, opportunityDamageTaken: 5,
      actions: [
        action({ id: 'power_strike', name: 'Power Strike', uses: 3, rolled: 3, hits: 2, damage: 11 }),
        action({ id: 'melee_attack', name: 'Melee attack', uses: 3, rolled: 3, hits: 1, damage: 5 }),
        action({ id: 'opportunity_attack', name: 'Opportunity attack', uses: 1, rolled: 1 }),
      ],
      swings: [{ modifier: 'conditions', hitsGained: 0, hitsLost: 1, hitsAvoided: 1, hitsSuffered: 0 }],
    },
  }),
  makeBattleCombatant({
    id: 'mira', name: 'Mira', profileId: 'mystic', profileName: 'Mystic 3', startHp: 18, endHp: 12, maxHp: 18,
    stats: {
      ...diceStats(10, 7, 15, 4), hits: 3, expectedHits: 2.2, damageDealt: 10, periodicDamage: 2, biggestHit: 4,
      attacksAgainst: 4, missesAgainst: 2, expectedHitsAgainst: 1.9, damageTaken: 6, healingDone: 12, overheal: 1, revives: 1, conditionsApplied: 2,
      apAvailable: 15, apSpent: 12, cellsMoved: 8, roundsStanding: 5,
      actions: [
        action({ id: 'mend', name: 'Mend', uses: 2, healing: 12 }),
        action({ id: 'firebolt', name: 'Firebolt', uses: 4, rolled: 4, hits: 3, damage: 8 }),
      ],
      swings: [{ modifier: 'channeling', hitsGained: 1, hitsLost: 0, hitsAvoided: 0, hitsSuffered: 0 }],
    },
  }),
];

const enemy = (id: string, name: string, profileName: string, hp: number, stats: Parameters<typeof makeBattleCombatant>[0] & object) =>
  makeBattleCombatant({ id, name, side: 'enemy', profileName, status: 'dead', startHp: hp, endHp: 0, maxHp: hp, ...stats });
const ENEMIES = [
  enemy('goblin', 'Goblin', 'Grunt', 10, { stats: {
    ...diceStats(12, 5, 14, 8), hits: 2, expectedHits: 1.8, damageDealt: 5, biggestHit: 3, attacksAgainst: 5, missesAgainst: 2, expectedHitsAgainst: 2.9, damageTaken: 10, falls: 1,
  } }),
  enemy('archer', 'Goblin Archer', 'Scout', 12, { stats: {
    ...diceStats(16, 13, 4, 18, 9), hits: 3, expectedHits: 2.6, damageDealt: 11, biggestHit: 5, attacksAgainst: 5, missesAgainst: 2, expectedHitsAgainst: 2.9, damageTaken: 12, falls: 1,
  } }),
  enemy('shaman', 'Shaman', 'Skirmisher', 10, { stats: {
    ...diceStats(11, 17, 6), hits: 2, expectedHits: 1.5, damageDealt: 7, biggestHit: 5, attacksAgainst: 3, missesAgainst: 1, expectedHitsAgainst: 1.8, damageTaken: 10, falls: 1,
  } }),
  enemy('ogre', 'Ogre', 'Brute', 28, { stats: {
    ...diceStats(15, 19, 3, 7, 12), hits: 3, expectedHits: 2.4, damageDealt: 20, biggestHit: 9, opportunityAttacksMade: 2, opportunityDamageDealt: 5, fallsCaused: 1, attacksAgainst: 7, missesAgainst: 3, expectedHitsAgainst: 4.1, damageTaken: 28, falls: 1,
  } }),
];
const LOOKOUT_STATS = {
  ...diceStats(14, 6), hits: 1, expectedHits: 0.9, damageDealt: 2, biggestHit: 2, attacksAgainst: 1, expectedHitsAgainst: 0.5, damageTaken: 4,
};
const UNSEEN = makeBattleCombatant({
  id: 'unseen', name: 'Unseen enemies', side: 'enemy', unseen: true, profileId: null, profileName: null, status: null, startHp: null, endHp: null, maxHp: null,
  stats: LOOKOUT_STATS,
});
const LOOKOUT = enemy('unseen', 'Goblin Lookout', 'Scout', 4, { stats: { ...LOOKOUT_STATS, falls: 1 } });

const FOGGED: BattleReport = makeBattleReport({
  encounterId: 'lab-encounter', name: 'The Old Mill', mapId: 'ruins', mapName: 'Ruins', fogOfWar: true, winningSide: 'party', rounds: 5,
  combatants: [...PARTY, ...ENEMIES, UNSEEN], roundDetails,
});
/** Without fog the Lookout has a name, and its fall in the last round shows. */
const FULL: BattleReport = {
  ...FOGGED, fogOfWar: false, combatants: [...PARTY, ...ENEMIES, LOOKOUT],
  roundDetails: roundDetails.map(r => r.roundNumber !== 5 ? r
    : { ...r, combatants: r.combatants.map(c => c.id === 'unseen' ? { ...c, falls: 1 } : c) }),
};

const CAST: CombatantDto[] = [
  makeCombatantDto({ id: 'kestrel', userId: 'lab-player', characterName: 'Kestrel', profileName: 'Ranger 3', maxHp: 20, currentHp: 15 }),
  makeCombatantDto({ id: 'bram', userId: 'lab-friend', characterName: 'Bram', profileName: 'Vanguard 3', maxHp: 29, currentHp: 7 }),
  makeCombatantDto({ id: 'mira', userId: 'lab-friend', characterName: 'Mira', profileName: 'Mystic 3', maxHp: 18, currentHp: 12 }),
];

const ENDING = {
  kind: 'ending' as const,
  map: { width: 20, height: 14 },
  combatants: CAST,
  planning: planningRowsFor(CAST),
  positions: { kestrel: { x: 5, y: 9 }, bram: { x: 9, y: 6 }, mira: { x: 8, y: 8 } },
  roundNumber: 6,
  viewers: { player: 'lab-player', gm: 'lab-gm' },
  outcome: {
    winningSide: 'party', finalRoundNumber: 5,
    results: [
      makeCharacterResult({ characterId: 'k', name: 'Kestrel', hpBefore: 20, hpAfter: 15, maxHp: 20 }),
      makeCharacterResult({ characterId: 'b', name: 'Bram', hpBefore: 29, hpAfter: 7, maxHp: 29 }),
      makeCharacterResult({ characterId: 'm', name: 'Mira', hpBefore: 18, hpAfter: 12, maxHp: 18 }),
    ],
  },
};

/** The result overlay with the battle's summary (H2.2b, SPRINT_H2_2B V1). */
export const BATTLE_END: LabScene = {
  ...ENDING,
  id: 'battle-end',
  title: 'Battle won',
  summary: 'The party won after five rounds. The overlay shows the result, everyone\'s HP and the party\'s numbers.',
  lookFor: ['Is the result still the first thing you read?', 'Can you tell at a glance who did what?', 'Is the way to the full report clear?'],
  report: FULL,
};

/** The report page (V3). */
export const BATTLE_REPORT: LabScene = {
  ...ENDING,
  id: 'battle-report',
  title: 'Battle report',
  summary: 'The full report of that battle. Open a row for that combatant\'s details; click a column to sort by it.',
  lookFor: [
    'Can you see when the battle turned (Bram fell in round 3, the Shaman in round 4)?',
    'Is it clear whether Bram played badly or rolled badly?',
    'Does "What stood out" tell each player something they can use?',
    'Do the details read as answers rather than a wall of numbers?',
  ],
  report: FULL,
  showReport: true,
};

/** The same battle fogged, as a player sees it: a lookout nobody saw is "Unseen enemies" (P7). */
export const BATTLE_REPORT_FOGGED: LabScene = {
  ...BATTLE_REPORT,
  id: 'battle-report-fogged',
  title: 'Battle report (fogged)',
  summary: 'The same battle in fog: the party never saw the lookout that shot at them in round 1 and that Kestrel shot in the last.',
  lookFor: ['Does the "Unseen enemies" row explain itself?', 'Is it clear which numbers leave them out?'],
  report: FOGGED,
};
