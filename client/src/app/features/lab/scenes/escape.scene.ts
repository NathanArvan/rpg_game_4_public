import { CombatantDto } from '../../../contracts/hub-contracts.generated';
import { makeCombatantDto, makeEscape, makePayload, makeRoll, makeTick } from '../../../testing/builders';
import { LabScene } from './scene.model';
import { planningRowsFor, scriptFor } from './scene-helpers';

const CAST: CombatantDto[] = [
  makeCombatantDto({ id: 'kestrel', userId: 'lab-player', characterName: 'Kestrel', profileId: 'ranger', profileName: 'Ranger 1', maxHp: 14, currentHp: 6 }),
  makeCombatantDto({ id: 'bram', userId: 'lab-player', characterName: 'Bram', profileId: 'vanguard', profileName: 'Vanguard 1', maxHp: 19, currentHp: 4 }),
  makeCombatantDto({ id: 'goblin', userId: 'lab-gm', characterName: 'Goblin', combatantType: 'monster', isAiControlled: true, maxHp: 10, currentHp: 2 }),
  makeCombatantDto({ id: 'ogre', userId: 'lab-gm', characterName: 'Ogre', combatantType: 'monster', isAiControlled: true, maxHp: 30, currentHp: 30 }),
];
const { defends, names, queue, strike, walk } = scriptFor(CAST);
const escape = (id: string) => makeEscape({ combatantId: id, combatantName: names[id], feedText: `${names[id]} escapes off the map` });

/** Leaving the battle (SPRINT_H2_2 E8): an enemy gets away, then a hero; another hero is dropped before he can. */
export const ESCAPE: LabScene = {
  id: 'escape',
  title: 'Escape off the map',
  kind: 'round',
  summary: 'The Goblin slips off the left edge while Kestrel runs for the right one. Bram tries to follow, but the Ogre drops him first; Kestrel gets away.',
  lookFor: [
    'Is it clear that they left, and didn\'t die?',
    'Is it clear why Bram is still there?',
    'Does the token leave in the direction you expect?',
  ],
  map: { width: 14, height: 9 },
  combatants: CAST,
  planning: planningRowsFor(CAST),
  positions: { goblin: { x: 0, y: 3 }, kestrel: { x: 10, y: 5 }, bram: { x: 13, y: 7 }, ogre: { x: 12, y: 7 } },
  roundNumber: 5,
  viewers: { player: 'lab-player', gm: 'lab-gm' },
  resolution: makePayload({
    newRoundNumber: 6,
    defeatedCombatantIds: ['bram'],
    updatedCombatants: planningRowsFor(CAST, {
      goblin: { isDefeated: true, status: 'escaped' }, kestrel: { isDefeated: true, status: 'escaped' },
      bram: { currentHp: 0, isDefeated: true, status: 'downed', bleedoutRoundsLeft: 2 },
    }),
    queues: [
      queue('kestrel', 4, { type: 'move', apCost: 1, targetCell: { x: 13, y: 4 } }, { type: 'escape', apCost: 1 }),
      queue('bram', 4, { type: 'defend', apCost: 1 }, { type: 'escape', apCost: 1 }),
      queue('goblin', 4, { type: 'escape', apCost: 1 }),
      queue('ogre', 4, { type: 'defend', apCost: 1 }, { type: 'melee_attack', apCost: 2, targetCombatantId: 'bram' }),
    ],
    ticks: [
      makeTick({ tickIndex: 0, movements: [walk('kestrel', [10, 5], [11, 4], [12, 4], [13, 4])], effects: [defends('bram'), defends('ogre')], escapes: [escape('goblin')] }),
      makeTick({
        tickIndex: 1,
        attacks: [strike('ogre', 'bram', {
          hit: true, damage: 6, targetNewHp: 0, targetDefeated: true, targetStatus: 'downed', roll: makeRoll({ d20: 16, targetDodge: 12 }),
          feedText: 'Ogre hits Bram for 6 damage (HP: 4 → 0)',
        })],
        escapes: [
          escape('kestrel'),
          makeEscape({ combatantId: 'bram', combatantName: 'Bram', wastedReason: 'fell', feedText: "Bram can't escape — knocked down first" }),
        ],
      }),
    ],
  }),
};
