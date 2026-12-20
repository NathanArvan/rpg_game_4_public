import { CombatantDto } from '../../../contracts/hub-contracts.generated';
import { makeCombatantDto, makePayload, makeRoll, makeTick } from '../../../testing/builders';
import { LabScene } from './scene.model';
import { planningRowsFor, scriptFor } from './scene-helpers';

const CAST: CombatantDto[] = [
  makeCombatantDto({ id: 'zara', userId: 'lab-player', characterName: 'Zara Forge', profileId: 'bruiser', profileName: 'Bruiser', maxHp: 14, currentHp: 14 }),
  makeCombatantDto({ id: 'isolde', userId: 'lab-player', characterName: 'Isolde Blade', profileId: 'scout', profileName: 'Scout', maxHp: 10, currentHp: 10 }),
  makeCombatantDto({ id: 'goblin', userId: 'lab-gm', characterName: 'Goblin', combatantType: 'monster', isAiControlled: true, profileId: 'grunt', profileName: 'Grunt' }),
  makeCombatantDto({ id: 'archer', userId: 'lab-gm', characterName: 'Goblin Archer', combatantType: 'monster', isAiControlled: true, profileId: 'grunt', profileName: 'Grunt' }),
];
const { queue, walk, strike, defends } = scriptFor(CAST);
const SHOT = "Isolde Blade's shot at Goblin hits for 4 damage (HP: 10 → 6)";

/**
 * A full round on a big map (playback framing): both sides close in from opposite ends, so the walks don't fit the
 * screen at the zoom the round starts at. Before each tick's movement the camera should pause, zoom out to fit every
 * walk, show the paths, pause, and then everyone glides together.
 */
export const LONG_MARCH: LabScene = {
  id: 'long-march',
  title: 'Long march (framing a big map)',
  kind: 'round',
  summary: 'Two heroes and two goblins walk toward each other across a 48×32 field, then Isolde shoots the Goblin.',
  lookFor: [
    'Is there a beat to breathe before the camera moves, and again before anyone walks?',
    'Does the camera fit every walk (start and end) without cutting anyone off, then stay still while they move?',
    'Do the path arrows make it clear who is going where, and get out of the way once the walking starts?',
    'Do the tokens speed up, glide and slow down, rather than tick from cell to cell?',
    'Try other pause lengths: add &timing=framePauseMs:800,pathPreviewMs:1000 to the URL.',
  ],
  map: { width: 48, height: 32 },
  combatants: CAST,
  planning: planningRowsFor(CAST),
  positions: { zara: { x: 10, y: 15 }, isolde: { x: 9, y: 19 }, goblin: { x: 38, y: 13 }, archer: { x: 39, y: 21 } },
  roundNumber: 1,
  viewers: { player: 'lab-player', gm: 'lab-gm' },
  resolution: makePayload({
    newRoundNumber: 2,
    updatedCombatants: planningRowsFor(CAST, { goblin: { currentHp: 6 } }),
    queues: [
      queue('zara', 4, { type: 'move', apCost: 1, targetCell: { x: 16, y: 15 } }, { type: 'move', apCost: 1, targetCell: { x: 18, y: 15 } }),
      queue('isolde', 5, { type: 'move', apCost: 1, targetCell: { x: 17, y: 17 } }, { type: 'ranged_attack', apCost: 2, targetCombatantId: 'goblin' }),
      queue('goblin', 4, { type: 'move', apCost: 1, targetCell: { x: 33, y: 13 } }, { type: 'move', apCost: 1, targetCell: { x: 29, y: 14 } }),
      queue('archer', 4, { type: 'move', apCost: 1, targetCell: { x: 35, y: 21 } }, { type: 'defend', apCost: 1 }),
    ],
    ticks: [
      makeTick({
        tickIndex: 0,
        movements: [
          walk('zara', [10, 15], [11, 15], [12, 15], [13, 15], [14, 15], [15, 15], [16, 15]),
          walk('isolde', [9, 19], [10, 18], [11, 17], [12, 17], [13, 17], [14, 17], [15, 17], [16, 17], [17, 17]),
          walk('goblin', [38, 13], [37, 13], [36, 13], [35, 13], [34, 13], [33, 13]),
          walk('archer', [39, 21], [38, 21], [37, 21], [36, 21], [35, 21]),
        ],
      }),
      makeTick({
        tickIndex: 1,
        movements: [
          walk('zara', [16, 15], [17, 15], [18, 15]),
          walk('goblin', [33, 13], [32, 13], [31, 14], [30, 14], [29, 14]),
        ],
        effects: [defends('archer')],
        attacks: [strike('isolde', 'goblin', {
          attackType: 'ranged_attack', hit: true, damage: 4, targetNewHp: 6, feedText: SHOT,
          roll: makeRoll({ d20: 15, accuracy: 3, targetDodge: 12 }),
        })],
      }),
    ],
  }),
};
