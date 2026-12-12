import { AbilityDto, ActiveConditionDto, CombatantDto, PlanningCombatantDto, ResolutionPayload } from '../../../contracts/hub-contracts.generated';
import {
  makeAbility, makeActiveCondition, makeCombatantDto, makePayload, makeReaction, makeRoll, makeTick,
  makePreparedAbility, makeUnusedReaction, makeWatching, makeLeyAffinity, makeLeyPoint,
} from '../../../testing/builders';
import { LabScene } from './scene.model';
import { planningRowsFor, scriptFor } from './scene-helpers';

/*
 * The old /preview page's board, as a scene: a 40×30 field with a hut, a wall, ley points, a hill and a mesa, four
 * combatants with loadouts and conditions, and a three-tick round with a wasted attack, an unused Brace and an
 * opportunity attack.
 */

const USER_PLAYER = 'user-player-1';
const USER_MONSTER = 'user-gm';

// Mock data is built with the test builders, so a contract that grows only needs a new default there.
const POWER_STRIKE: AbilityDto = makeAbility({
  id: 'power_strike', name: 'Power Strike', description: 'A heavy melee blow: weapon damage +4.', apCost: 3, cooldown: 2, tags: ['melee'],
});
const FIREBOLT: AbilityDto = makeAbility({
  id: 'firebolt', name: 'Firebolt', description: 'A bolt of flame at a target up to 8 cells away: d8 + 1.', apCost: 3, cooldown: 1,
  tags: ['flame', 'ranged', 'spell'], targeting: { range: 8 },
});
/** Loadouts (3B.3), and Firebolt shown on cooldown. */
const CLEAVE: AbilityDto = makeAbility({
  id: 'cleave', name: 'Cleave', description: 'A wide swing that hits every adjacent enemy, each with its own roll.', apCost: 3, cooldown: 2,
  tags: ['melee'], targeting: { kind: 'auto' },
});
const TWIN_SHOT: AbilityDto = makeAbility({
  id: 'twin_shot', name: 'Twin Shot', description: 'Two quick shots at up to two enemies within 8 cells.', apCost: 3, cooldown: 1,
  tags: ['ranged'], targeting: { kind: 'combatants', range: 8, count: 2 },
});
const MEND: AbilityDto = makeAbility({
  id: 'mend', name: 'Mend', description: 'Heal an ally within 3 cells (or yourself) for d6 + 2.', apCost: 2, cooldown: 2,
  tags: ['healing'], targeting: { filter: 'ally', range: 3, includeSelf: true },
});
const DASH: AbilityDto = makeAbility({
  id: 'dash', name: 'Dash', description: 'Sprint up to 3 cells, on top of your normal movement.', apCost: 1, cooldown: 2,
  tags: ['movement'], targeting: { kind: 'self', filter: 'ally', range: 0 },
  move: { to: 'cell', maxCells: 3, usesMovementBudget: false },
});
const CHARGE: AbilityDto = makeAbility({
  id: 'charge', name: 'Charge', description: 'Run at an enemy up to 6 cells away and strike: weapon damage, +3 if you covered 2+ cells.', apCost: 3, cooldown: 2,
  tags: ['melee', 'movement'], targeting: { range: 6 },
  move: { to: 'target', maxCells: 6, usesMovementBudget: true },
});
/** A prepared reaction (3B.6 PR 2): queued last, it watches for the rest of the round. */
const BRACE: AbilityDto = makePreparedAbility({
  description: 'Ends your queue. Until the end of the round, strike the first enemy that steps into your reach (weapon die + 2).',
});
const ABILITIES: Record<string, AbilityDto[]> = {
  c1: [POWER_STRIKE, CLEAVE, FIREBOLT, BRACE], c2: [TWIN_SHOT, MEND, DASH, CHARGE], c3: [BRACE], c4: [POWER_STRIKE, CHARGE],
};
const COOLDOWNS: Record<string, Record<string, number>> = { c1: { firebolt: 1 } };
/** Conditions (3B.4): Zara is Emboldened, Goblin 1 is Marked and Exposed. */
const CONDITIONS: Record<string, ActiveConditionDto[]> = {
  c1: [
    makeActiveCondition({ condition: { id: 'emboldened', name: 'Emboldened', harmful: false, description: '+2 damage on every hit.', modifiers: { damageDealt: 2 } }, roundsLeft: 0 }),
    makeActiveCondition({ condition: { id: 'slowed', name: 'Slowed', description: '2 fewer cells of movement each round.', modifiers: { movement: -2 } }, roundsLeft: 0, sourceId: 'c3' }),
    makeActiveCondition({ condition: { id: 'weakened', name: 'Weakened', description: '1 less AP each round.', modifiers: { ap: -1 } }, roundsLeft: 0, sourceId: 'c4' }),
  ],
  c4: [makeActiveCondition({ condition: { id: 'stunned', name: 'Stunned', description: "Can't act.", modifiers: { blocks: ['all'] } }, roundsLeft: 0, sourceId: 'c1' })],
  c3: [
    makeActiveCondition({ condition: { id: 'marked', name: 'Marked', description: 'Takes 2 extra damage from every hit.', modifiers: { damageTaken: { percent: 0, flat: 2, tags: [] } } }, roundsLeft: 1, sourceId: 'c2' }),
    makeActiveCondition({ condition: { id: 'exposed', name: 'Exposed', description: '-3 Dodge: easier to hit.', modifiers: { dodge: -3 } }, roundsLeft: 1, sourceId: 'c2' }),
  ],
};

/** Effective budgets and blocks the server would send for the mock conditions above (3B.4 PR 3). */
const BUDGETS: Record<string, Partial<PlanningCombatantDto>> = {
  c1: { movementRange: 2, maxAp: 3, baseMovementRange: 4, baseMaxAp: 4 },
  c4: { blocks: [{ kind: 'all', conditionId: 'stunned', conditionName: 'Stunned' }, { kind: 'move', conditionId: 'stunned', conditionName: 'Stunned' }] },
};

const COMBATANTS_DTO: CombatantDto[] = [
  makeCombatantDto({ id: 'c1', userId: USER_PLAYER, characterId: 'ch1', characterName: 'Zara Forge', currentHp: 8, maxHp: 10, profileId: 'bruiser', profileName: 'Bruiser', movementRange: 4, maxAp: 4,
    leyAffinities: [makeLeyAffinity({ id: 'ravager', name: 'Ravager', description: '+1 melee damage per power.' })] }),
  makeCombatantDto({ id: 'c2', userId: 'user-player-2', characterId: 'ch2', characterName: 'Isolde Blade', currentHp: 4, maxHp: 6, profileId: 'scout', profileName: 'Scout', movementRange: 8, maxAp: 5 }),
  makeCombatantDto({ id: 'c3', userId: USER_MONSTER, characterName: 'Goblin 1', currentHp: 17, maxHp: 20, combatantType: 'monster', isAiControlled: true, profileId: 'grunt', profileName: 'Grunt', movementRange: 5, maxAp: 4 }),
  makeCombatantDto({ id: 'c4', userId: USER_MONSTER, characterName: 'Goblin 2', currentHp: 17, maxHp: 20, combatantType: 'monster', isAiControlled: false, profileId: 'brute', profileName: 'Brute', movementRange: 4, maxAp: 4 }),
].map(c => ({ ...c, abilities: ABILITIES[c.id] ?? [] }));

const PLANNING_COMBATANTS: PlanningCombatantDto[] = planningRowsFor(COMBATANTS_DTO, Object.fromEntries(COMBATANTS_DTO.map(c =>
  [c.id, { cooldowns: COOLDOWNS[c.id] ?? {}, conditions: CONDITIONS[c.id] ?? [], ...BUDGETS[c.id] }])));

const NAMES: Record<string, string> = Object.fromEntries(COMBATANTS_DTO.map(c => [c.id, c.characterName]));

const MOCK_MAP_WIDTH = 40;
const MOCK_MAP_HEIGHT = 30;

const MOCK_POSITIONS: Record<string, { x: number; y: number }> = {
  c1: { x: 8, y: 10 },
  c2: { x: 1, y: 8 },
  c3: { x: 5, y: 13 },
  c4: { x: 33, y: 24 },
};

/**
 * Mock terrain (3M.2): a walled hut with a doorway on its south side, and a wall across the field with a gap in it.
 * '.' floor, '#' wall.
 */
const MOCK_TERRAIN: string[] = Array.from({ length: MOCK_MAP_HEIGHT }, (_, y) =>
  Array.from({ length: MOCK_MAP_WIDTH }, (_, x) => {
    const hutWall = x >= 12 && x <= 18 && y >= 5 && y <= 11 && (x === 12 || x === 18 || y === 5 || y === 11);
    const hutDoor = y === 11 && x === 15;
    const fieldWall = y === 18 && x >= 20 && x <= 34 && x !== 27;
    return (hutWall && !hutDoor) || fieldWall ? '#' : '.';
  }).join(''));

/**
 * Mock ley points (3M.5): Zara Forge (a Ravager) stands on the raw heart, a flame forge by the far wall, and a life grove
 * with a water stream running through it.
 */
const MOCK_LEY_POINTS = [
  makeLeyPoint({ id: 'heart', at: { x: 8, y: 10 }, power: 3 }),
  makeLeyPoint({ id: 'forge', shape: 'area', at: { x: 30, y: 21 }, radius: 1, power: 2, aspect: 'flame' }),
  makeLeyPoint({ id: 'grove', shape: 'area', at: { x: 4, y: 20 }, radius: 2, power: 2, aspect: 'life' }),
  makeLeyPoint({ id: 'stream', shape: 'line', at: null, path: [{ x: 0, y: 20 }, { x: 9, y: 20 }, { x: 14, y: 25 }], power: 1, aspect: 'water' }),
];

/**
 * Mock heights (3M PR 6): a stepped hill east of the hut (slopes all round, three levels at the top) and a sheer mesa
 * (two levels, cliffs on every side) south of the field wall, to tune the shading, slope chevrons and cliff edges.
 */
const MOCK_HEIGHTS: number[][] = Array.from({ length: MOCK_MAP_HEIGHT }, (_, y) =>
  Array.from({ length: MOCK_MAP_WIDTH }, (_, x) => {
    if (x >= 20 && x <= 24 && y >= 22 && y <= 26) return 2; // the mesa
    return Math.max(0, 3 - Math.max(Math.abs(x - 28), Math.abs(y - 9))); // the hill
  }));

/** Earlier rounds' log, oldest line first. */
const MOCK_FEED = [
  '— Round 1 Resolution —',
  'Zara Forge moves to (8, 10)',
  'Goblin 1 moves to (5, 14)',
  '— Round 2 Resolution —',
  'Isolde Blade shoots at Goblin 1 for 3 damage (HP: 20 → 17)',
  'Goblin 2 shoots at Zara Forge for 2 damage (HP: 10 → 8)',
  'Zara Forge shoots at Goblin 2 for 3 damage (HP: 20 → 17)',
  'Goblin 1 shoots at Isolde Blade for 2 damage (HP: 6 → 4)',
];

const { queue, walk, strike, defends } = scriptFor(COMBATANTS_DTO);

/**
 * A three-tick round (3B.2 queues): action i of every queue resolves in tick i.
 *   Zara (4 AP):   move → melee Goblin 1 → move away (Goblin 1's opportunity attack hits her as she steps off, 3B.6)
 *   Isolde (5 AP): ranged Goblin 1 → ranged Goblin 2 → defend
 *   Goblin 1 (4):  ranged Isolde → Brace                (watches from tick 2; nobody steps in, so it goes unused, 3B.6)
 *   Goblin 2 (4):  move → melee Zara (out of reach: wasted) → defend
 */
const MOCK_RESOLUTION: ResolutionPayload = makePayload({
  newRoundNumber: 4,
  unusedReactions: [makeUnusedReaction({ combatantId: 'c3', combatantName: NAMES['c3'], feedText: "Goblin 1's Brace goes unused" })],
  updatedCombatants: PLANNING_COMBATANTS,
  queues: [
    queue('c1', 4,
      { type: 'move', apCost: 1, targetCell: { x: 6, y: 12 } },
      { type: 'melee_attack', apCost: 2, targetCombatantId: 'c3' },
      { type: 'move', apCost: 1, targetCell: { x: 8, y: 10 } }),
    queue('c2', 5,
      { type: 'ranged_attack', apCost: 2, targetCombatantId: 'c3' },
      { type: 'ranged_attack', apCost: 2, targetCombatantId: 'c4' },
      { type: 'defend', apCost: 1 }),
    queue('c3', 4,
      { type: 'ranged_attack', apCost: 2, targetCombatantId: 'c2' },
      { type: 'ability', apCost: 2, abilityId: 'brace' }),
    queue('c4', 4,
      { type: 'move', apCost: 1, targetCell: { x: 6, y: 14 } },
      { type: 'melee_attack', apCost: 2, targetCombatantId: 'c1' },
      { type: 'defend', apCost: 1 }),
  ],
  ticks: [
    makeTick({
      tickIndex: 0,
      movements: [walk('c1', [8, 10], [7, 11], [6, 12]), walk('c4', [6, 16], [6, 15], [6, 14])],
      attacks: [
        strike('c2', 'c3', { attackType: 'ranged_attack', hit: false, targetNewHp: 17, feedText: 'Isolde Blade shoots at Goblin 1 — miss', roll: makeRoll({ d20: 6, accuracy: 2, targetDodge: 12 }) }),
        strike('c3', 'c2', { attackType: 'ranged_attack', hit: true, damage: 2, targetNewHp: 2, feedText: 'Goblin 1 shoots at Isolde Blade for 2 damage (HP: 4 → 2)', roll: makeRoll({ d20: 15, accuracy: 1, targetDodge: 11 }) }),
      ],
    }),
    makeTick({
      tickIndex: 1,
      watching: [makeWatching({ combatantId: 'c3', combatantName: NAMES['c3'], feedText: 'Goblin 1 prepares Brace' })],
      attacks: [
        strike('c1', 'c3', { hit: true, damage: 5, targetNewHp: 12, feedText: 'Zara Forge strikes Goblin 1 for 5 damage (HP: 17 → 12)', roll: makeRoll({ d20: 13, accuracy: 3, targetDodge: 12 }) }),
        strike('c2', 'c4', { attackType: 'ranged_attack', hit: true, damage: 3, targetNewHp: 14, feedText: 'Isolde Blade shoots at Goblin 2 for 3 damage (HP: 17 → 14)', roll: makeRoll({ d20: 17, accuracy: 2, targetDodge: 12 }) }),
        strike('c4', 'c1', { hit: false, targetNewHp: 8, wasted: true, feedText: "Goblin 2's attack on Zara Forge fails — out of melee range", wastedReason: 'out_of_melee_reach' }),
      ],
    }),
    makeTick({
      tickIndex: 2,
      movements: [walk('c1', [6, 12], [7, 11], [8, 10])],
      reactions: [makeReaction({
        reactorId: 'c3', reactorName: NAMES['c3'], triggerId: 'c1', triggerName: NAMES['c1'], step: 1,
        feedText: "Goblin 1's opportunity attack on Zara Forge hits for 2 damage (HP: 8 → 6)",
        attack: strike('c3', 'c1', { hit: true, damage: 2, targetNewHp: 6, feedText: "Goblin 1's opportunity attack on Zara Forge hits for 2 damage (HP: 8 → 6)", roll: makeRoll({ d20: 14, accuracy: 2, targetDodge: 13 }) }),
      })],
      effects: [defends('c2'), defends('c4')],
    }),
  ],
});

export const PREVIEW_FIELD: LabScene = {
  id: 'preview-field',
  title: 'Preview Field (kitchen sink)',
  kind: 'round',
  summary: 'The old /preview board: walls, ley points, a hill and a mesa, four combatants with loadouts and conditions, and a ' +
    'three-tick round with a wasted attack, an unused Brace and an opportunity attack.',
  lookFor: [
    'Can you tell, tick by tick, who acted on whom?',
    'Does the feed line up with what the board is showing at that moment?',
    'Condition chips, cooldowns and budgets in the tracker and the action bar.',
  ],
  map: { width: MOCK_MAP_WIDTH, height: MOCK_MAP_HEIGHT, details: { terrain: MOCK_TERRAIN, leyPoints: MOCK_LEY_POINTS, heights: MOCK_HEIGHTS } },
  combatants: COMBATANTS_DTO,
  planning: PLANNING_COMBATANTS,
  positions: MOCK_POSITIONS,
  roundNumber: 3,
  feed: MOCK_FEED,
  lockedIn: ['Isolde Blade'],
  viewers: { player: USER_PLAYER, gm: USER_MONSTER },
  resolution: MOCK_RESOLUTION,
};
