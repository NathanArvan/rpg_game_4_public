import { CombatantDto } from '../../../contracts/hub-contracts.generated';
import { STAMINA_RULES, makeAbilityUse, makeBlocked, makeCombatantDto, makePayload, makeRoll, makeStamina, makeStaminaChange, makeTick } from '../../../testing/builders';
import { LabScene } from './scene.model';
import { planningRowsFor, scriptFor } from './scene-helpers';

const CAST: CombatantDto[] = [
  makeCombatantDto({ id: 'bram', userId: 'lab-player', characterName: 'Bram', profileId: 'vanguard', profileName: 'Vanguard 1', maxHp: 24, currentHp: 20 }),
  makeCombatantDto({ id: 'kestrel', userId: 'lab-player', characterName: 'Kestrel', profileId: 'ranger', profileName: 'Ranger 1', maxHp: 14, currentHp: 14 }),
  makeCombatantDto({ id: 'goblin', userId: 'lab-gm', characterName: 'Goblin', combatantType: 'monster', isAiControlled: true, profileId: 'grunt', profileName: 'Grunt' }),
  makeCombatantDto({ id: 'ogre', userId: 'lab-gm', characterName: 'Ogre', combatantType: 'monster', isAiControlled: true, profileId: 'brute', profileName: 'Brute', maxHp: 20, currentHp: 20 }),
];
const { names, queue, strike } = scriptFor(CAST);

const BRAM = makeStamina({ current: 9 });
const KESTREL = makeStamina({ current: 5, max: 10, defence: 14, defenceKind: 'dodge', blockValue: 0, blocksRanged: false, poise: 0 });
const GOBLIN = makeStamina({ current: 4, max: 8, defence: 12, defenceKind: 'dodge', blockValue: 0, blocksRanged: false, poise: 0 });
const OGRE = makeStamina({ current: 11, max: 14, defence: 11, blockValue: 2, blocksRanged: false, poise: 2, armour: 1, impact: 3 });
const change = (id: string, before: number, stamina: number, extra = {}) =>
  makeStaminaChange({ combatantId: id, combatantName: names[id], before, stamina, ...extra });

/** Every new event of the stamina rules (SPRINT_STAMINA_PROTOTYPE P6): a block, a dodge, Winded, Staggered, recovery. */
export const STAMINA: LabScene = {
  id: 'stamina',
  title: 'Stamina: block, dodge, Winded, Staggered',
  kind: 'round',
  summary: 'Bram blocks the Goblin and Shield Bashes it into Staggered, so it loses its next action; Kestrel dodges the Ogre and runs out of stamina; then everyone recovers.',
  lookFor: [
    'Can you tell a block from a dodge from a miss without reading the feed?',
    'Does the stamina bar run down with the blow that caused it?',
    'Is it clear why the Goblin does nothing in tick 2, and why the Ogre\'s last hit is so hard?',
  ],
  map: { width: 10, height: 7 },
  combatants: CAST,
  staminaRules: STAMINA_RULES,
  planning: planningRowsFor(CAST, { bram: { stamina: BRAM }, kestrel: { stamina: KESTREL }, goblin: { stamina: GOBLIN }, ogre: { stamina: OGRE } }),
  positions: { bram: { x: 3, y: 3 }, goblin: { x: 4, y: 3 }, kestrel: { x: 5, y: 1 }, ogre: { x: 6, y: 1 } },
  roundNumber: 3,
  viewers: { player: 'lab-player', gm: 'lab-gm' },
  resolution: makePayload({
    newRoundNumber: 4,
    updatedCombatants: planningRowsFor(CAST, {
      bram: { currentHp: 19, stamina: { ...BRAM, current: 7 } }, kestrel: { currentHp: 5, stamina: { ...KESTREL, current: 1 } },
      goblin: { currentHp: 7, stamina: { ...GOBLIN, current: 2 } }, ogre: { stamina: { ...OGRE, current: 7 } },
    }),
    queues: [
      queue('bram', 4, { type: 'ability', apCost: 3, abilityId: 'shield_bash', targetCombatantId: 'goblin' }),
      queue('kestrel', 5, { type: 'ranged_attack', apCost: 2, targetCombatantId: 'ogre' }, { type: 'move', apCost: 1, targetCell: { x: 5, y: 1 } }),
      queue('goblin', 4, { type: 'melee_attack', apCost: 2, targetCombatantId: 'bram' }, { type: 'melee_attack', apCost: 2, targetCombatantId: 'bram' }),
      queue('ogre', 4, { type: 'melee_attack', apCost: 2, targetCombatantId: 'kestrel' }, { type: 'melee_attack', apCost: 2, targetCombatantId: 'kestrel' }),
    ],
    ticks: [
      makeTick({
        tickIndex: 0,
        abilityUses: [makeAbilityUse({ combatantId: 'bram', combatantName: 'Bram', abilityId: 'shield_bash', abilityName: 'Shield Bash' })],
        attacks: [
          strike('goblin', 'bram', {
            defended: 'blocked', damage: 1, damageAbsorbed: 3, staminaDamage: 1, targetNewHp: 19, roll: makeRoll({ d20: 11, accuracy: 0, targetDodge: 15 }),
            feedText: "Goblin's attack on Bram is blocked: 1 damage, −1 stamina (HP: 20 → 19)",
          }),
          strike('bram', 'goblin', {
            abilityId: 'shield_bash', hit: true, damage: 3, staminaDamage: 5, targetNewHp: 7, roll: makeRoll({ d20: 14, accuracy: 1, targetDodge: 12 }),
            feedText: "Bram's Shield Bash hits Goblin for 3 damage, −5 stamina (HP: 10 → 7)",
          }),
          strike('ogre', 'kestrel', {
            defended: 'dodged', staminaDamage: 2, targetNewHp: 14, roll: makeRoll({ d20: 8, accuracy: 2, targetDodge: 14 }),
            feedText: "Kestrel dodges Ogre's attack (−2 stamina)",
          }),
          strike('kestrel', 'ogre', { attackType: 'ranged_attack', targetNewHp: 20, roll: makeRoll({ d20: 3, accuracy: 2, targetDodge: 11 }), feedText: 'Kestrel shoots at Ogre and misses' }),
        ],
        stamina: [
          change('bram', 9, 3), change('ogre', 11, 8),
          change('kestrel', 5, 0, { winded: true, feedText: 'Kestrel is Winded' }),
          change('goblin', 4, -4, { winded: true, staggered: true, feedText: 'Goblin is Staggered and loses their next action this round' }),
        ],
      }),
      makeTick({
        tickIndex: 1,
        blocked: [makeBlocked({ combatantId: 'goblin', combatantName: 'Goblin', conditionId: 'staggered', conditionName: 'Staggered', feedText: 'Goblin is Staggered and loses an action' })],
        attacks: [strike('ogre', 'kestrel', {
          hit: true, damage: 9, windedDamage: 4, staminaDamage: 3, targetNewHp: 5, roll: makeRoll({ d20: 9, accuracy: 2, targetDodge: 8 }),
          feedText: 'Ogre strikes Kestrel for 9 damage (+4 winded), −3 stamina (HP: 14 → 5)',
        })],
        stamina: [change('ogre', 8, 5), change('kestrel', 0, -3)],
      }),
    ],
    staminaRecovered: ([['bram', 4, 7], ['kestrel', 4, 1], ['goblin', 6, 2], ['ogre', 2, 7]] as [string, number, number][]).map(([id, amount, stamina]) =>
      ({ combatantId: id, combatantName: names[id], amount, stamina, feedText: `${names[id]} recovers ${amount} stamina` })),
  }),
};
