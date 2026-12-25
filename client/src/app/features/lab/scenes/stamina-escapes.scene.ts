import { CombatantDto } from '../../../contracts/hub-contracts.generated';
import { STAMINA_RULES, makeAbilityUse, makeCombatantDto, makePayload, makeRoll, makeStamina, makeStaminaChange, makeTick } from '../../../testing/builders';
import { LabScene } from './scene.model';
import { planningRowsFor, scriptFor } from './scene-helpers';

const CAST: CombatantDto[] = [
  makeCombatantDto({ id: 'bram', userId: 'lab-player', characterName: 'Bram', profileId: 'vanguard', profileName: 'Vanguard 1', maxHp: 24, currentHp: 15 }),
  makeCombatantDto({ id: 'wren', userId: 'lab-player', characterName: 'Wren', profileId: 'rogue', profileName: 'Rogue 1', maxHp: 14, currentHp: 9 }),
  ...['1', '2', '3', '4'].map(n => makeCombatantDto({
    id: `goblin${n}`, userId: 'lab-gm', characterName: `Goblin ${n}`, combatantType: 'monster', isAiControlled: true, profileId: 'grunt', profileName: 'Grunt',
  })),
];
const { names, queue, strike, walk } = scriptFor(CAST);

const BRAM = makeStamina({ current: -1 });
const WREN = makeStamina({ current: -2, defenceKind: 'dodge', blockValue: 0, blocksRanged: false, poise: 0 });
const GOBLIN = makeStamina({ current: 6, max: 8, defence: 12, defenceKind: 'dodge', blockValue: 0, blocksRanged: false, poise: 0 });
const GOBLINS = ['goblin1', 'goblin2', 'goblin3', 'goblin4'];
const change = (id: string, before: number, stamina: number) => makeStaminaChange({ combatantId: id, combatantName: names[id], before, stamina });

/** The two escapes (SPRINT_STAMINA_PROTOTYPE E1, E2), both used while Winded. */
export const STAMINA_ESCAPES: LabScene = {
  id: 'stamina-escapes',
  title: 'Stamina: Hold Fast and Break Away',
  kind: 'round',
  summary: 'Bram and Wren are both Winded with two goblins on each. Bram Holds Fast, gets his guard back and blocks; Wren Breaks Away, and the swings meant for her hit nothing.',
  lookFor: [
    'Does Bram\'s stamina come back before the first blow lands on him?',
    'Is it clear that nobody got a free swing at Wren as she left?',
    'Do the two escapes feel different?',
  ],
  map: { width: 14, height: 9 },
  combatants: CAST,
  staminaRules: STAMINA_RULES,
  planning: planningRowsFor(CAST, { bram: { stamina: BRAM }, wren: { stamina: WREN }, ...Object.fromEntries(GOBLINS.map(id => [id, { stamina: GOBLIN }])) }),
  positions: {
    bram: { x: 3, y: 5 }, goblin1: { x: 2, y: 6 }, goblin2: { x: 4, y: 6 }, wren: { x: 10, y: 5 }, goblin3: { x: 9, y: 6 }, goblin4: { x: 11, y: 6 },
  },
  roundNumber: 4,
  viewers: { player: 'lab-player', gm: 'lab-gm' },
  resolution: makePayload({
    newRoundNumber: 5,
    updatedCombatants: planningRowsFor(CAST, {
      bram: { currentHp: 14, stamina: { ...BRAM, current: 12 } }, wren: { stamina: { ...WREN, current: 4 } },
      ...Object.fromEntries(GOBLINS.map(id => [id, { stamina: { ...GOBLIN, current: 8 } }])),
    }),
    queues: [
      queue('bram', 4, { type: 'ability', apCost: 2, abilityId: 'hold_fast' }),
      queue('wren', 4, { type: 'ability', apCost: 2, abilityId: 'break_away', targetCell: { x: 10, y: 1 } }),
      ...GOBLINS.map((id, i) => queue(id, 4, { type: 'melee_attack', apCost: 2, targetCombatantId: i < 2 ? 'bram' : 'wren' })),
    ],
    ticks: [
      makeTick({
        tickIndex: 0,
        movements: [{ ...walk('wren', [10, 5], [10, 4], [10, 3], [10, 2], [10, 1]), abilityId: 'break_away', disengaging: true }],
        abilityUses: [
          makeAbilityUse({
            combatantId: 'bram', combatantName: 'Bram', abilityId: 'hold_fast', abilityName: 'Hold Fast', staminaRestored: 4,
            feedText: "Bram uses Hold Fast and regains 4 stamina (can't be Staggered this round)",
          }),
          makeAbilityUse({ combatantId: 'wren', combatantName: 'Wren', abilityId: 'break_away', abilityName: 'Break Away', feedText: 'Wren uses Break Away' }),
        ],
        attacks: [
          strike('goblin1', 'bram', {
            defended: 'blocked', damage: 1, damageAbsorbed: 3, staminaDamage: 1, targetNewHp: 14, roll: makeRoll({ d20: 11, targetDodge: 15 }),
            feedText: "Goblin 1's attack on Bram is blocked: 1 damage, −1 stamina (HP: 15 → 14)",
          }),
          strike('goblin2', 'bram', {
            targetNewHp: 14, roll: makeRoll({ d20: 4, targetDodge: 15 }), feedText: 'Goblin 2 attacks Bram and misses',
          }),
          ...['goblin3', 'goblin4'].map(id => strike(id, 'wren', {
            wasted: true, wastedReason: 'out_of_melee_reach', targetNewHp: 9, feedText: `${names[id]}'s attack on Wren fails — out of reach`,
          })),
        ],
        stamina: [change('bram', -1, 2), ...GOBLINS.map(id => change(id, 6, 3))],
      }),
    ],
    staminaRecovered: ([['bram', 10, 12], ['wren', 6, 4], ...GOBLINS.map(id => [id, 5, 8])] as [string, number, number][]).map(([id, amount, stamina]) =>
      ({ combatantId: id, combatantName: names[id], amount, stamina, feedText: `${names[id]} recovers ${amount} stamina` })),
  }),
};
