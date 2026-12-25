/**
 * Test data builders for hub contracts and client state (TESTING_ROADMAP item 4).
 *
 * Each builder returns a complete, valid object with neutral defaults; pass only the fields a
 * test cares about. When a contract gains a required field, add its default here and nowhere
 * else: specs (and the Scene Lab's scenes, /lab) never spell out a whole contract object themselves.
 *
 * Names default to ids (`attackerName` = `attackerId`, `characterName` = `id`, …), since most
 * specs use the same string for both.
 */
import {
  MapDto,
  CallOutResult, EscapeResultDto, HideResult, RevealedResult, SpottedResult, CombatantStaminaDto, StaminaChangeDto, StaminaRulesDto,
  IntelDto,
  TerrainTypeDto,
  LeyAffinityDto,
  LeyPointDto,
  AbilityConditionDto,
  AbilityDto,
  ActiveConditionDto,
  AbilityTargetingDto,
  AbilityUseResult,
  AttackResult,
  AttackRollDto,
  BleedoutResultDto,
  CombatantDto,
  CombatantQueueDto,
  ConditionDto,
  ConditionModifiersDto,
  ConditionResult,
  EffectResult,
  ExpiredConditionDto,
  HealResult,
  MovementResult,
  PeriodicResultDto,
  PlanningCombatantDto,
  PositionDto,
  QueuedActionDto,
  ResolutionPayload,
  ReactionResult,
  TickResult, BlockedActionResult, UnusedReactionDto, WatchingResult, CharacterResultDto, EncounterSnapshot,
  RejoinSessionResult } from '../contracts/hub-contracts.generated';
import { Combatant } from '../state/encounter/encounter.model';
import { ActionStats, BattleCombatant, BattleReport, BattleStats, BattleSummary } from '../features/battles/battle.model';

// --- Abilities ---

/** Targeting defaults: one enemy in melee reach. */
export function makeTargeting(overrides: Partial<AbilityTargetingDto> = {}): AbilityTargetingDto {
  return { kind: 'combatant', filter: 'enemy', range: 1, count: null, includeSelf: false, ...overrides };
}

/**
 * An ability; defaults to a Power Strike-like melee attack (3 AP, cooldown 2). `targeting` may be
 * partial: it's merged over {@link makeTargeting}'s defaults.
 */
export function makeAbility(
  overrides: Partial<Omit<AbilityDto, 'targeting'>> & { targeting?: Partial<AbilityTargetingDto> } = {},
): AbilityDto {
  const { targeting, ...rest } = overrides;
  const id = rest.id ?? 'power_strike';
  return {
    id, name: id, description: '', apCost: 3, cooldown: 2, tags: [], move: null, appliesConditions: [],
    activation: 'active', trigger: null, channeled: null, requiresChanneling: false, stamina: null,
    ...rest,
    targeting: makeTargeting(targeting),
  };
}

// --- Ley points (3M.5) ---

/** A ley affinity; defaults to Ravager (+1 melee damage per power). `perPower` may be partial. */
export function makeLeyAffinity(
  overrides: Partial<Omit<LeyAffinityDto, 'perPower'>> & { perPower?: Partial<ConditionModifiersDto> } = {},
): LeyAffinityDto {
  const { perPower, ...rest } = overrides;
  const id = rest.id ?? 'ravager';
  return {
    id, name: id.charAt(0).toUpperCase() + id.slice(1), description: '', cooldownReduction: 0, healingDone: 0,
    ...rest,
    perPower: makeModifiers(perPower ?? (rest.id === undefined ? { damageDealt: 1, attackKind: 'melee' } : {})),
  };
}

/** A ley point as the server sends it; defaults to a raw power-3 point "heart" at (0, 0). */
export function makeLeyPoint(overrides: Partial<LeyPointDto> = {}): LeyPointDto {
  return { id: 'heart', shape: 'point', power: 3, aspect: null, at: { x: 0, y: 0 }, radius: null, path: null, ...overrides };
}

/** A ley point written as in a map file or contracts/ley-field-cases.json ([x, y] cells) → the wire shape. */
export function leyPointFromFile(p: {
  id: string; shape: string; power: number; aspect?: string; at?: number[]; radius?: number; path?: number[][];
}): LeyPointDto {
  const at = ([x, y]: number[]) => ({ x, y });
  return {
    id: p.id, shape: p.shape, power: p.power, aspect: p.aspect ?? null,
    at: p.at ? at(p.at) : null, radius: p.radius ?? null, path: p.path ? p.path.map(at) : null,
  };
}

// --- Conditions (3B.4) ---

/** Modifiers that change nothing; override the ones a test needs. */
export function makeModifiers(overrides: Partial<ConditionModifiersDto> = {}): ConditionModifiersDto {
  return {
    accuracy: 0, dodge: 0, attackKind: 'any', damageDealt: 0, damageTaken: null, movement: 0, ap: 0, periodic: null, blocks: [],
    ...overrides,
  };
}

/** A condition definition; defaults to Marked (harmful, +2 damage taken). `modifiers` may be partial. */
export function makeCondition(
  overrides: Partial<Omit<ConditionDto, 'modifiers'>> & { modifiers?: Partial<ConditionModifiersDto> } = {},
): ConditionDto {
  const { modifiers, ...rest } = overrides;
  const id = rest.id ?? 'marked';
  return {
    id, name: id, description: '', harmful: true, tags: [],
    ...rest,
    modifiers: makeModifiers(modifiers ?? (rest.id ? {} : { damageTaken: { percent: 0, flat: 2, tags: [] } })),
  };
}

/** A condition on a combatant; defaults to Marked until the end of the round. */
export function makeActiveCondition(
  overrides: Partial<Omit<ActiveConditionDto, 'condition'>> & { condition?: Parameters<typeof makeCondition>[0] } = {},
): ActiveConditionDto {
  const { condition, ...rest } = overrides;
  return { roundsLeft: 0, sourceId: null, ...rest, condition: makeCondition(condition) };
}

/** A condition an ability applies; defaults to Marked for 1 round, no hit needed. */
export function makeAbilityCondition(
  overrides: Partial<Omit<AbilityConditionDto, 'condition'>> & { condition?: Parameters<typeof makeCondition>[0] } = {},
): AbilityConditionDto {
  const { condition, ...rest } = overrides;
  return { duration: 1, requiresHit: false, ...rest, condition: makeCondition(condition) };
}

/** One condition result in a tick; defaults to Marked applied by 'a' to 'b' with Mark, until the end of next round. */
export function makeConditionResult(overrides: Partial<ConditionResult> = {}): ConditionResult {
  const sourceId = overrides.sourceId ?? 'a';
  const targetId = overrides.targetId ?? 'b';
  const conditionId = overrides.conditionId ?? 'marked';
  return {
    sourceId, sourceName: sourceId, targetId, targetName: targetId, conditionId, conditionName: conditionId,
    harmful: true, abilityId: 'mark', result: 'applied', roundsLeft: 1, wastedReason: null, feedText: '',
    ...overrides,
  };
}

/** A condition that ran out at the end of the round; defaults to Marked on c1. */
export function makeExpiredCondition(overrides: Partial<ExpiredConditionDto> = {}): ExpiredConditionDto {
  const combatantId = overrides.combatantId ?? 'c1';
  const conditionId = overrides.conditionId ?? 'marked';
  return { combatantId, combatantName: combatantId, conditionId, conditionName: conditionId, feedText: '', ...overrides };
}

/** One periodic effect at the end of the round (3B.4 PR 2); defaults to Burning dealing 3 to c1 (10 → 7). */
export function makePeriodic(overrides: Partial<PeriodicResultDto> = {}): PeriodicResultDto {
  const combatantId = overrides.combatantId ?? 'c1';
  return {
    combatantId, combatantName: combatantId, conditionId: 'burning', conditionName: 'Burning', harmful: true,
    tags: ['flame'], kind: 'damage', amount: 3, conditionDamage: 0, newHp: 7, status: 'standing', fell: false, feedText: '',
    ...overrides,
  };
}

// --- Combatants ---

/** A combatant row as the server sends it in PlanningPhaseStarted / ResolutionCompleted. Standing, 10/10 HP, 4 AP. */
/**
 * The server's terrain table (3M PR 5), as MapDto.terrainTypes carries it. Pinned to contracts/terrain-types.json by
 * pathfinding-cases.spec.ts (the app build can't import JSON, and the Scene Lab's scenes use these builders).
 */
export const TERRAIN_TYPES: readonly TerrainTypeDto[] = [
  { code: '.', name: 'Floor', moveCost: 1, blocksMovement: false, blocksSight: false },
  { code: '#', name: 'Wall', moveCost: null, blocksMovement: true, blocksSight: true },
  { code: ',', name: 'Rough ground', moveCost: 2, blocksMovement: false, blocksSight: false },
  { code: '~', name: 'Shallow water', moveCost: 2, blocksMovement: false, blocksSight: false },
  { code: 'T', name: 'Thicket', moveCost: 2, blocksMovement: false, blocksSight: true },
  { code: '=', name: 'Deep water', moveCost: null, blocksMovement: true, blocksSight: false },
  { code: 'x', name: 'Chasm', moveCost: null, blocksMovement: true, blocksSight: false },
];

/** A blank 20×20 map with nobody on it (3M.2: no map file, all-floor terrain, the server's terrain table). */
export function makeMapDto(overrides: Partial<MapDto> = {}): MapDto {
  const gridWidth = overrides.gridWidth ?? 20;
  const gridHeight = overrides.gridHeight ?? 20;
  return {
    gridWidth, gridHeight, positions: {}, mapId: null, mapName: null,
    terrain: Array.from({ length: gridHeight }, () => '.'.repeat(gridWidth)),
    terrainTypes: TERRAIN_TYPES.map(t => ({ ...t })),
    heights: null, leyPoints: [], aspects: null,
    ...overrides,
  };
}

export function makePlanningCombatant(overrides: Partial<PlanningCombatantDto> = {}): PlanningCombatantDto {
  const id = overrides.id ?? 'c1';
  return {
    id, userId: 'me', characterName: id, currentHp: 10, maxHp: 10, isDefeated: false,
    combatantType: 'player', isAiControlled: false, profileId: 'test', profileName: 'Test',
    movementRange: 6, maxAp: 4, status: 'standing', bleedoutRoundsLeft: 0, abilities: [], cooldowns: {}, conditions: [],
    baseMovementRange: overrides.movementRange ?? 6, baseMaxAp: overrides.maxAp ?? 4, blocks: [], opportunityAttacks: true,
    leyAffinities: [], visionRange: 8, perception: 0, position: null, isHidden: false, traits: [], apCosts: null,
    channelingPowerBonus: 0, stamina: null,
    ...overrides,
  };
}

/** The stamina rules' numbers as the server sends them (SPRINT_STAMINA_PROTOTYPE T1). */
export const STAMINA_RULES: StaminaRulesDto = {
  attackCost: 3, recovery: 2, recoveryPerAp: 2, debtLimit: 6, baseDefence: 8, windedDamage: 4,
};

/** A combatant's stamina; defaults to a full Vanguard (12, blocks at 15). */
export function makeStamina(overrides: Partial<CombatantStaminaDto> = {}): CombatantStaminaDto {
  return {
    current: overrides.max ?? 12, max: 12, defence: 15, defenceKind: 'block', dodgeCost: 2, blockValue: 3, blocksRanged: true,
    poise: 1, armour: 0, impact: 2, ...overrides,
  };
}

/** A tick's stamina change; defaults to `b` going from 8 to 6. */
export function makeStaminaChange(overrides: Partial<StaminaChangeDto> = {}): StaminaChangeDto {
  const combatantId = overrides.combatantId ?? 'b';
  return { combatantId, combatantName: combatantId, before: 8, stamina: 6, winded: false, staggered: false, feedText: null, ...overrides };
}

/** A combatant as the server sends it in EncounterStarted. */
export function makeCombatantDto(overrides: Partial<CombatantDto> = {}): CombatantDto {
  const id = overrides.id ?? 'c1';
  return {
    id, userId: 'me', characterId: '', characterName: id, currentHp: 10, maxHp: 10,
    combatantType: 'player', isAiControlled: false, profileId: 'test', profileName: 'Test',
    movementRange: 6, maxAp: 4, abilities: [], conditions: [], opportunityAttacks: true, leyAffinities: [],
    visionRange: 8, perception: 0, isHidden: false, traits: [],
    ...overrides,
  };
}

/** A combatant in EncounterState (the client model). */
export function makeCombatant(overrides: Partial<Combatant> = {}): Combatant {
  const id = overrides.id ?? 'c1';
  return {
    id, userId: 'me', characterId: '', characterName: id, currentHp: 10, maxHp: 10, isDefeated: false,
    status: 'standing', bleedoutRoundsLeft: 0, combatantType: 'player', isAiControlled: false,
    profileName: 'Test', movementRange: 6, maxAp: 4, abilities: [], cooldowns: {}, conditions: [],
    baseMovementRange: overrides.movementRange ?? 6, baseMaxAp: overrides.maxAp ?? 4, blocks: [], opportunityAttacks: true,
    leyAffinities: [], visionRange: 8, perception: 0, isHidden: false, traits: [], apCosts: {}, channelingPowerBonus: 0, stamina: null,
    ...overrides,
  };
}

// --- Resolution: queues ---

/** One resolved queue entry; defaults to a 1-AP defend. */
export function makeQueuedAction(overrides: Partial<QueuedActionDto> = {}): QueuedActionDto {
  return { type: 'defend', apCost: 1, targetCombatantId: null, targetCell: null, abilityId: null, targetCombatantIds: null, tick: null, ...overrides };
}

/** A combatant's resolved queue; `actions` defaults to none. */
export function makeQueue(overrides: Partial<CombatantQueueDto> = {}): CombatantQueueDto {
  const combatantId = overrides.combatantId ?? 'c1';
  return { combatantId, combatantName: combatantId, maxAp: 4, actions: [], ...overrides };
}

// --- Resolution: tick results ---

/** A move. `finalPosition` defaults to the last cell of `path`; `path` defaults to one step from (0,0) to (1,0). */
export function makeMove(overrides: Partial<MovementResult> = {}): MovementResult {
  const combatantId = overrides.combatantId ?? 'c1';
  const path: PositionDto[] = overrides.path ?? [{ x: 0, y: 0 }, { x: 1, y: 0 }];
  return {
    combatantId, combatantName: combatantId, path, finalPosition: path[path.length - 1],
    wasBlocked: false, blockedByCombatantId: null, abilityId: null, stopReason: 'none', disengaging: false, pathSteps: null,
    ...overrides,
  };
}

/** An attack; defaults to a basic melee miss with no roll shown, the target still standing at 10 HP. */
export function makeAttack(overrides: Partial<AttackResult> = {}): AttackResult {
  const attackerId = overrides.attackerId ?? 'a';
  const targetId = overrides.targetId ?? 'b';
  return {
    attackerId, attackerName: attackerId, targetId, targetName: targetId, attackType: 'melee_attack',
    hit: false, damage: 0, targetNewHp: 10, targetDefeated: false, wasted: false, feedText: '',
    roll: null, wastedReason: null, targetStatus: 'standing', finishingBlow: false, abilityId: null, moveBonus: 0,
    conditionDamage: 0, interceptedFromId: null, channelingDamage: 0, traitDamage: 0, traitDamageName: null, ambushDamage: 0,
    defended: null, staminaDamage: 0, windedDamage: 0, damageAbsorbed: 0,
    ...overrides,
  };
}

/** A hit check; conditions changed nothing unless overridden (3B.4). */
export function makeRoll(overrides: Partial<AttackRollDto> = {}): AttackRollDto {
  return {
    d20: 10, accuracy: 0, targetDodge: 10, conditionAccuracy: 0, conditionDodge: 0, reactionDodge: 0,
    channelingAccuracy: 0, channelingDodge: 0, heightAccuracy: 0, ambushAccuracy: 0,
    traitAccuracy: 0, traitDodge: 0, traitAccuracyName: null, traitDodgeName: null, ...overrides,
  };
}

/** A heal; defaults to a Mend for 0 on a standing target at 10 HP. */
export function makeHeal(overrides: Partial<HealResult> = {}): HealResult {
  const healerId = overrides.healerId ?? 'a';
  const targetId = overrides.targetId ?? 'b';
  return {
    healerId, healerName: healerId, targetId, targetName: targetId, abilityId: 'mend',
    amount: 0, targetNewHp: 10, revived: false, targetStatus: 'standing', wastedReason: null, feedText: '',
    channelingHealing: 0,
    ...overrides,
  };
}

/** An effect; defaults to a defend. */
export function makeEffect(overrides: Partial<EffectResult> = {}): EffectResult {
  return { combatantId: 'c1', effectType: 'defend', description: '', targetCombatantId: null, wastedReason: null, ...overrides };
}

/** An ability activation; defaults to Power Strike with no targets. */
export function makeAbilityUse(overrides: Partial<AbilityUseResult> = {}): AbilityUseResult {
  const combatantId = overrides.combatantId ?? 'c1';
  const abilityId = overrides.abilityId ?? 'power_strike';
  return {
    combatantId, combatantName: combatantId, abilityId, abilityName: abilityId, targetIds: [], wastedReason: null, feedText: '',
    staminaRestored: null, ...overrides,
  };
}

/** A tick with nothing in it; `tickIndex` defaults to 0. */
export function makeTick(overrides: Partial<TickResult> = {}): TickResult {
  return {
    tickIndex: 0, movements: [], attacks: [], effects: [], abilityUses: [], heals: [], conditions: [], blocked: [],
    reactions: [], watching: [], sightings: null, callOuts: null, hides: null, revealed: null, spotted: null, stamina: null, escapes: null, ...overrides,
  };
}

/** A Call Out (3C PR 3); defaults to `a` reporting `b` standing at (3, 4). */
/** A Hide attempt (3C PR 4). */
export function makeHide(overrides: Partial<HideResult> = {}): HideResult {
  return { combatantId: 'k', combatantName: 'k', success: true, seenById: null, seenByName: null, feedText: 'k hides', ...overrides };
}

/** Someone leaving the battle, or trying to (SPRINT_H2_2 E8). */
export function makeEscape(overrides: Partial<EscapeResultDto> = {}): EscapeResultDto {
  return { combatantId: 'g', combatantName: 'g', wastedReason: null, feedText: 'g escapes off the map', ...overrides };
}

/** A Hidden combatant giving itself away (3C PR 4). */
export function makeRevealed(overrides: Partial<RevealedResult> = {}): RevealedResult {
  return { combatantId: 'g', combatantName: 'g', step: 0, feedText: 'g springs from hiding!', ...overrides };
}

/** A Hidden combatant spotted at the end of a tick (3C PR 4). */
export function makeSpotted(overrides: Partial<SpottedResult> = {}): SpottedResult {
  return {
    hiddenId: 'g', hiddenName: 'g', spotterId: 'k', spotterName: 'k', roll: null, perception: 0, automatic: true,
    feedText: 'k spots g! (right next to it)', ...overrides,
  };
}

export function makeCallOut(overrides: Partial<CallOutResult> = {}): CallOutResult {
  const callerId = overrides.callerId ?? 'a';
  return {
    callerId, callerName: overrides.callerName ?? callerId,
    reported: [{ combatantId: 'b', name: 'b', position: { x: 3, y: 4 }, status: 'standing' }],
    feedText: `${callerId} calls out: b at (3, 4)`,
    ...overrides,
  };
}

/** A last known enemy position (3C PR 3); defaults to `g` reported by Kestrel at (5, 5) last round, targetable. */
export function makeIntel(overrides: Partial<IntelDto> = {}): IntelDto {
  return {
    combatantId: 'g', name: 'Goblin', cell: { x: 5, y: 5 }, round: 1, tick: 0, source: 'reported', reporterName: 'Kestrel',
    targetable: true, ...overrides,
  };
}

/**
 * A reaction (3B.6); defaults to `b`'s opportunity attack on `a` at step 1, a hit for 3 (10 → 7). `attack` defaults to
 * a matching hit by the reactor on the mover; pass `attack: null` for a reaction without one.
 */
export function makeReaction(overrides: Partial<ReactionResult> = {}): ReactionResult {
  const reactorId = overrides.reactorId ?? 'b';
  const triggerId = overrides.triggerId ?? 'a';
  const feedText = overrides.feedText ?? `${reactorId}'s opportunity attack on ${triggerId} hits for 3 damage (HP: 10 → 7)`;
  return {
    reactorId, reactorName: reactorId, triggerId, triggerName: triggerId, kind: 'opportunity', abilityId: null, abilityName: null,
    step: 1, feedText,
    attack: makeAttack({ attackerId: reactorId, targetId: triggerId, hit: true, damage: 3, targetNewHp: 7, feedText, roll: makeRoll({ d20: 12 }) }),
    ...overrides,
  };
}

/** A prepared ability (3B.6 PR 2); defaults to Brace (2 AP, cooldown 1, enemy enters reach, targets the trigger). */
export function makePreparedAbility(
  overrides: Partial<Omit<AbilityDto, 'targeting'>> & { targeting?: Partial<AbilityTargetingDto> } = {},
): AbilityDto {
  const id = overrides.id ?? 'brace';
  return makeAbility({
    id, name: id === 'brace' ? 'Brace' : id, apCost: 2, cooldown: 1, tags: ['melee'], activation: 'prepared',
    trigger: { kind: 'enemy_enters_reach', range: null, attackKind: null, description: 'Reacts when an enemy steps into reach' },
    ...overrides,
    targeting: { kind: 'trigger', filter: 'enemy', range: 0, ...overrides.targeting },
  });
}

/** A prepared reaction starting to watch (3B.6 PR 2); defaults to `c1`'s Brace. */
export function makeWatching(overrides: Partial<WatchingResult> = {}): WatchingResult {
  const combatantId = overrides.combatantId ?? 'c1';
  const abilityName = overrides.abilityName ?? 'Brace';
  return {
    combatantId, combatantName: combatantId, abilityId: 'brace', abilityName, feedText: `${combatantId} prepares ${abilityName}`,
    ...overrides,
  };
}

/** A prepared reaction that never fired this round (3B.6 PR 2); defaults to `c1`'s Brace. */
export function makeUnusedReaction(overrides: Partial<UnusedReactionDto> = {}): UnusedReactionDto {
  const combatantId = overrides.combatantId ?? 'c1';
  const abilityName = overrides.abilityName ?? 'Brace';
  return {
    combatantId, combatantName: combatantId, abilityId: 'brace', abilityName, feedText: `${combatantId}'s ${abilityName} goes unused`,
    ...overrides,
  };
}

/** An action a condition stopped (3B.4 PR 3); defaults to `c1`'s melee attack blocked by Stunned. */
export function makeBlocked(overrides: Partial<BlockedActionResult> = {}): BlockedActionResult {
  const combatantId = overrides.combatantId ?? 'c1';
  return {
    combatantId, combatantName: combatantId, actionType: 'melee_attack', abilityId: null, conditionId: 'stunned',
    conditionName: 'Stunned', block: 'all', feedText: `${combatantId} is Stunned and can't act`, ...overrides,
  };
}

/** End-of-round bleedout for a downed combatant; defaults to one round fewer, 1 left. */
export function makeBleedout(overrides: Partial<BleedoutResultDto> = {}): BleedoutResultDto {
  const combatantId = overrides.combatantId ?? 'c1';
  return { combatantId, combatantName: combatantId, roundsLeft: 1, died: false, feedText: '', ...overrides };
}

/** A ResolutionCompleted payload: no ticks, round 2 next, nobody defeated or revived. */
export function makePayload(overrides: Partial<ResolutionPayload> = {}): ResolutionPayload {
  return {
    ticks: [], newRoundNumber: 2, defeatedCombatantIds: [], updatedCombatants: [], queues: [], endOfRound: [], revivedCombatantIds: [],
    expiredConditions: [], periodic: [], unusedReactions: [], fogged: false, staminaRecovered: null,
    ...overrides,
  };
}

/** A character's battle result (H2.1, SPRINT_H2_1 R3): Mira, unhurt and uninjured by default. */
export function makeCharacterResult(overrides: Partial<CharacterResultDto> = {}): CharacterResultDto {
  return {
    characterId: 'ch1', name: 'Mira', hpBefore: 14, hpAfter: 14, maxHp: 14, injuriesGained: 0, maxHpLost: 0, leftBehind: false,
    ...overrides,
  };
}

/**
 * The active encounter as RejoinSession returns it (SPRINT_H2_1 R5): round 2 being planned, the hero alone on a blank
 * 20×20 map at (1, 2), nothing planned or locked in, no timer.
 */
export function makeSnapshot(overrides: Partial<EncounterSnapshot> = {}): EncounterSnapshot {
  return {
    started: {
      encounterId: 'enc-1',
      combatants: [makeCombatantDto({ id: 'hero', characterId: 'ch1' })],
      map: makeMapDto({ positions: { hero: { x: 1, y: 2 } } }),
      fogOfWar: false,
      intelSharing: 'shared',
    },
    planning: {
      roundNumber: 2, planningTimerDurationSeconds: 0, apCosts: { move: 1 }, intel: [], staminaRules: null,
      combatants: [makePlanningCombatant({ id: 'hero', position: { x: 1, y: 2 } })],
    },
    roundPhase: 'planning', planningTimerExpiresAt: null, myPlans: {}, lockedInNames: [],
    ...overrides,
  };
}

/** RejoinSession's answer (SPRINT_H2_1 R5): a player back in session ABC123 with the battle {@link makeSnapshot} gives. */
export function makeRejoinResult(overrides: Partial<RejoinSessionResult> = {}): RejoinSessionResult {
  return {
    joinCode: 'ABC123', campaignId: 'camp-1', gameSessionId: 'sess-1', isGm: false,
    players: [{ userId: 'me', displayName: 'Ann', characterId: 'ch1', isOnline: true }],
    quickBattlePresetId: null, encounter: makeSnapshot(),
    ...overrides,
  };
}

// --- Battle reports (H2.2b) ---

/** A combatant's stats; all zero. */
export function makeBattleStats(overrides: Partial<BattleStats> = {}): BattleStats {
  return {
    attacksRolled: 0, hits: 0, expectedHits: 0, attacksWasted: [],
    damageDealt: 0, overkill: 0, periodicDamage: 0, damageToAllies: 0, biggestHit: 0, fallsCaused: 0, finishingBlows: 0,
    d20Average: null, d20Counts: Array(20).fill(0),
    attacksAgainst: 0, missesAgainst: 0, expectedHitsAgainst: 0, damageTaken: 0, falls: 0, attacksIntercepted: 0, damageIntercepted: 0,
    healingDone: 0, overheal: 0, healingReceived: 0, revives: 0, stabilizes: 0, conditionsApplied: 0, conditionsResisted: 0,
    apAvailable: 0, apSpent: 0, apWasted: 0, actionsBlocked: 0, cellsMoved: 0, roundsStanding: 0,
    opportunityAttacksMade: 0, opportunityDamageDealt: 0, opportunityAttacksProvoked: 0, opportunityDamageTaken: 0,
    reactionsPrepared: 0, reactionsFired: 0, actions: [], swings: [],
    ...overrides,
  };
}

/** The dice part of a combatant's stats, from its attack d20s. */
export function diceStats(...d20s: number[]): Pick<BattleStats, 'attacksRolled' | 'd20Average' | 'd20Counts'> {
  const total = d20s.reduce((sum, d) => sum + d, 0);
  return {
    attacksRolled: d20s.length,
    d20Average: d20s.length ? Math.round(total * 10 / d20s.length) / 10 : null,
    d20Counts: Array.from({ length: 20 }, (_, i) => d20s.filter(d => d === i + 1).length),
  };
}

export function makeActionStats(overrides: Partial<ActionStats> = {}): ActionStats {
  const id = overrides.id ?? 'melee_attack';
  return { id, name: id, uses: 0, rolled: 0, hits: 0, wasted: 0, damage: 0, healing: 0, ...overrides };
}

/** A report row: a party member at full HP; `stats` may be partial. */
export function makeBattleCombatant(
  overrides: Partial<Omit<BattleCombatant, 'stats'>> & { stats?: Partial<BattleStats> } = {},
): BattleCombatant {
  const { stats, ...rest } = overrides;
  const id = rest.id ?? 'hero';
  return {
    id, name: id, side: 'party', isMine: false, unseen: false, profileId: 'skirmisher', profileName: 'Skirmisher', status: 'standing',
    startHp: 10, endHp: 10, maxHp: 10, insights: [], ...rest, stats: makeBattleStats(stats),
  };
}

/** A finished battle's report: one hero who won in a round. */
export function makeBattleReport(overrides: Partial<BattleReport> = {}): BattleReport {
  return {
    encounterId: 'enc-1', name: 'Campaign', presetId: null, mapId: null, mapName: null, fogOfWar: false, winningSide: 'party', rounds: 1,
    startedAt: '2026-12-24T18:00:00Z', endedAt: '2026-12-24T18:10:00Z', combatants: [makeBattleCombatant()], roundDetails: [],
    ...overrides,
  };
}

/** A row of the past battles list. */
export function makeBattleSummary(overrides: Partial<BattleSummary> = {}): BattleSummary {
  return {
    encounterId: 'enc-1', name: 'Campaign', presetId: null, mapId: null, mapName: null, winningSide: 'party', rounds: 3,
    endedAt: '2026-12-24T18:10:00Z', myCharacters: ['Mira'], ...overrides,
  };
}
