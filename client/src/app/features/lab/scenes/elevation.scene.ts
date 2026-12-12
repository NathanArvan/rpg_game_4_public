import { CombatantDto } from '../../../contracts/hub-contracts.generated';
import { makeCombatantDto } from '../../../testing/builders';
import { LabScene } from './scene.model';
import { heightGrid, planningRowsFor } from './scene-helpers';

const W = 18;
const H = 12;

/**
 * Elevation (3M PR 6) with nothing happening: a round hill west (slopes on every side, three levels up), a mesa east
 * (two levels, cliffs all round) reached by a one-cell ramp on its west face, and a level-1 ledge in the south-east.
 */
const HEIGHTS = heightGrid(W, H, (x, y) => {
  if (x >= 11 && x <= 14 && y >= 3 && y <= 7) return 2; // the mesa
  if (x === 10 && y === 5) return 1;                    // its ramp
  if (x >= 13 && y >= 10) return 1;                     // a ledge
  return Math.max(0, 3 - Math.max(Math.abs(x - 5), Math.abs(y - 6))); // the hill
});

const CAST: CombatantDto[] = [
  makeCombatantDto({ id: 'hero', userId: 'lab-player', characterName: 'Zara Forge', profileId: 'bruiser', profileName: 'Bruiser', maxHp: 14, currentHp: 14 }),
  makeCombatantDto({ id: 'sentry', userId: 'lab-gm', characterName: 'Goblin Sentry', combatantType: 'monster', isAiControlled: true, profileId: 'grunt', profileName: 'Grunt' }),
  makeCombatantDto({ id: 'archer', userId: 'lab-gm', characterName: 'Goblin Archer', combatantType: 'monster', isAiControlled: true, profileId: 'grunt', profileName: 'Grunt' }),
];

export const ELEVATION: LabScene = {
  id: 'elevation',
  title: 'Elevation: hill, mesa, ramp',
  kind: 'still',
  summary: 'A three-level hill (slopes all round), a two-level mesa with cliffs and a one-cell ramp, and a low ledge. ' +
    'Zara stands on the hilltop above the Sentry; an archer holds the mesa.',
  lookFor: [
    'Can you read the height of every cell at a glance, without the Heights toggle?',
    'Slopes (walkable, +1 going up) vs cliffs (impassable): is the difference obvious?',
    'Which way is uphill on a slope edge?',
    'Hover cells for "Height n" tooltips; select Zara to see the move range climb the slopes.',
  ],
  map: { width: W, height: H, details: { heights: HEIGHTS } },
  combatants: CAST,
  planning: planningRowsFor(CAST),
  positions: { hero: { x: 5, y: 6 }, sentry: { x: 7, y: 8 }, archer: { x: 12, y: 5 } },
  roundNumber: 1,
  viewers: { player: 'lab-player', gm: 'lab-gm' },
};
