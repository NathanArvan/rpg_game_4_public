import { CombatantDto } from '../../../contracts/hub-contracts.generated';
import { makeCombatantDto, makePayload, makeReaction, makeRoll, makeTick } from '../../../testing/builders';
import { LabScene } from './scene.model';
import { planningRowsFor, scriptFor } from './scene-helpers';

const CAST: CombatantDto[] = [
  makeCombatantDto({ id: 'hero', userId: 'lab-player', characterName: 'Zara Forge', profileId: 'bruiser', profileName: 'Bruiser', maxHp: 14, currentHp: 14 }),
  makeCombatantDto({ id: 'goblin', userId: 'lab-gm', characterName: 'Goblin', combatantType: 'monster', isAiControlled: true, profileId: 'grunt', profileName: 'Grunt' }),
];
const { queue, walk, strike, defends } = scriptFor(CAST);
const HIT = "Goblin's opportunity attack on Zara Forge hits for 3 damage (HP: 14 → 11)";

/** One event (3B.6): Zara walks out of the Goblin's reach without Disengaging, and gets hit on her first step. */
export const OPPORTUNITY_ATTACK: LabScene = {
  id: 'opportunity-attack',
  title: 'Opportunity attack',
  kind: 'event',
  summary: 'Zara walks three cells away from the Goblin next to her. Her first step leaves its reach, so it strikes.',
  lookFor: [
    'Is it clear the hit came from the Goblin, and why (she left its reach)?',
    'Does the hit land at the step where it happened, mid-walk?',
    'Does the feed line read as cause and effect?',
  ],
  map: { width: 10, height: 6 },
  combatants: CAST,
  planning: planningRowsFor(CAST),
  positions: { hero: { x: 3, y: 2 }, goblin: { x: 2, y: 2 } },
  roundNumber: 1,
  viewers: { player: 'lab-player', gm: 'lab-gm' },
  resolution: makePayload({
    newRoundNumber: 2,
    updatedCombatants: planningRowsFor(CAST, { hero: { currentHp: 11 } }),
    queues: [
      queue('hero', 4, { type: 'move', apCost: 1, targetCell: { x: 6, y: 2 } }),
      queue('goblin', 4, { type: 'defend', apCost: 1 }),
    ],
    ticks: [makeTick({
      tickIndex: 0,
      movements: [walk('hero', [3, 2], [4, 2], [5, 2], [6, 2])],
      reactions: [makeReaction({
        reactorId: 'goblin', reactorName: 'Goblin', triggerId: 'hero', triggerName: 'Zara Forge', step: 1, feedText: HIT,
        attack: strike('goblin', 'hero', { hit: true, damage: 3, targetNewHp: 11, feedText: HIT, roll: makeRoll({ d20: 14, accuracy: 2, targetDodge: 12 }) }),
      })],
      effects: [defends('goblin')],
    })],
  }),
};
