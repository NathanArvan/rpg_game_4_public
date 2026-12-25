// AUTO-GENERATED — do not edit by hand.
// Source: C# records in server/src/RpgGame.Api/Contracts/Hub/
// Regenerate: npm run contracts:hub
export interface AbilityDto {
  id: string;
  name: string;
  description: string;
  apCost: number;
  cooldown: number;
  tags: string[];
  targeting: AbilityTargetingDto;
  move: AbilityMoveDto | null;
  appliesConditions: AbilityConditionDto[] | null;
  activation: string;
  trigger: AbilityTriggerDto | null;
  channeled: AbilityChanneledDto | null;
  requiresChanneling: boolean;
  stamina: AbilityStaminaDto | null;
}

export interface AbilityStaminaDto {
  cost: number;
  isAttack: boolean;
  isEffort: boolean;
  restores: number;
}

export interface AbilityChanneledDto {
  minPower: number;
  aspect: string | null;
  description: string;
  appliesConditions: AbilityConditionDto[];
}

export interface LeyAffinityDto {
  id: string;
  name: string;
  description: string;
  perPower: ConditionModifiersDto;
  cooldownReduction: number;
  healingDone: number;
}

export interface TraitDto {
  id: string;
  name: string;
  description: string;
}

export interface AbilityTriggerDto {
  kind: string;
  range: number | null;
  attackKind: string | null;
  description: string;
}

export interface AbilityMoveDto {
  to: string;
  maxCells: number;
  usesMovementBudget: boolean;
}

export interface AbilityTargetingDto {
  kind: string;
  filter: string;
  range: number;
  count: number | null;
  includeSelf: boolean;
}

export interface AbilityUseResult {
  combatantId: string;
  combatantName: string;
  abilityId: string;
  abilityName: string;
  targetIds: string[];
  wastedReason: string | null;
  feedText: string;
  staminaRestored: number | null;
}

export interface ActionRejectedPayload {
  reason: string;
}

export interface CombatantDefeatedPayload {
  combatantId: string;
}

export interface CombatantDto {
  id: string;
  userId: string;
  characterId: string;
  characterName: string;
  currentHp: number;
  maxHp: number;
  combatantType: string;
  isAiControlled: boolean;
  profileId: string;
  profileName: string;
  movementRange: number;
  maxAp: number;
  abilities: AbilityDto[] | null;
  conditions: ActiveConditionDto[] | null;
  opportunityAttacks: boolean;
  leyAffinities: LeyAffinityDto[] | null;
  visionRange: number;
  perception: number;
  isHidden: boolean;
  traits: TraitDto[] | null;
}

export interface ConditionDto {
  id: string;
  name: string;
  description: string;
  harmful: boolean;
  tags: string[];
  modifiers: ConditionModifiersDto;
}

export interface ConditionModifiersDto {
  accuracy: number;
  dodge: number;
  attackKind: string;
  damageDealt: number;
  damageTaken: ConditionDamageTakenDto | null;
  movement: number;
  ap: number;
  periodic: ConditionPeriodicDto | null;
  blocks: string[];
}

export interface ConditionDamageTakenDto {
  percent: number;
  flat: number;
  tags: string[];
}

export interface ConditionPeriodicDto {
  kind: string;
  die: string | null;
  bonus: number;
}

export interface ActiveConditionDto {
  condition: ConditionDto;
  roundsLeft: number;
  sourceId: string | null;
}

export interface ConditionBlockDto {
  kind: string;
  conditionId: string;
  conditionName: string;
}

export interface AbilityConditionDto {
  condition: ConditionDto;
  duration: number;
  requiresHit: boolean;
}

export interface ConditionResult {
  sourceId: string | null;
  sourceName: string | null;
  targetId: string;
  targetName: string;
  conditionId: string;
  conditionName: string;
  harmful: boolean;
  abilityId: string | null;
  result: string;
  roundsLeft: number;
  wastedReason: string | null;
  feedText: string;
}

export interface PeriodicResultDto {
  combatantId: string;
  combatantName: string;
  conditionId: string;
  conditionName: string;
  harmful: boolean;
  tags: string[];
  kind: string;
  amount: number;
  conditionDamage: number;
  newHp: number;
  status: string;
  fell: boolean;
  feedText: string;
}

export interface ExpiredConditionDto {
  combatantId: string;
  combatantName: string;
  conditionId: string;
  conditionName: string;
  feedText: string;
}

export interface EncounterEndedPayload {
  encounterId: string;
  winningSide: string;
  finalRoundNumber: number;
  results: CharacterResultDto[];
}

export interface CharacterResultDto {
  characterId: string;
  name: string;
  hpBefore: number;
  hpAfter: number;
  maxHp: number;
  injuriesGained: number;
  maxHpLost: number;
  leftBehind: boolean;
}

export interface EncounterStartedPayload {
  encounterId: string;
  combatants: CombatantDto[];
  map: MapDto;
  fogOfWar: boolean;
  intelSharing: string;
}

export interface PositionDto {
  x: number;
  y: number;
}

export interface TerrainTypeDto {
  code: string;
  name: string;
  moveCost: number | null;
  blocksMovement: boolean;
  blocksSight: boolean;
}

export interface LeyPointDto {
  id: string;
  shape: string;
  power: number;
  aspect: string | null;
  at: PositionDto | null;
  radius: number | null;
  path: PositionDto[] | null;
}

export interface AspectsDto {
  names: string[];
  opposed: string[][];
}

export interface MapDto {
  gridWidth: number;
  gridHeight: number;
  positions: { [key: string]: PositionDto };
  mapId: string | null;
  mapName: string | null;
  terrain: string[];
  terrainTypes: TerrainTypeDto[];
  heights: number[][] | null;
  leyPoints: LeyPointDto[];
  aspects: AspectsDto | null;
}

export interface MonsterAddedPayload {
  monster: PlanningCombatantDto;
  spawnPosition: PositionDto;
}

export interface PlannedActionEntry {
  type: string;
  targetCell: PositionDto | null;
  targetCombatantId: string | null;
  abilityId: string | null;
  targetCombatantIds: string[] | null;
}

export interface PlannedActionArray {
  actions: PlannedActionEntry[];
}

export interface PlanningPhaseStartedPayload {
  roundNumber: number;
  planningTimerDurationSeconds: number;
  combatants: PlanningCombatantDto[];
  apCosts: { [key: string]: number };
  intel: IntelDto[] | null;
  staminaRules: StaminaRulesDto | null;
}

export interface StaminaRulesDto {
  attackCost: number;
  recovery: number;
  recoveryPerAp: number;
  debtLimit: number;
  baseDefence: number;
  windedDamage: number;
}

export interface CombatantStaminaDto {
  current: number;
  max: number;
  defence: number;
  defenceKind: string;
  dodgeCost: number;
  blockValue: number;
  blocksRanged: boolean;
  poise: number;
  armour: number;
  impact: number;
}

export interface IntelDto {
  combatantId: string;
  name: string;
  cell: PositionDto;
  round: number;
  tick: number;
  source: string;
  reporterName: string | null;
  targetable: boolean;
}

export interface PlanningCombatantDto {
  id: string;
  userId: string;
  characterName: string;
  currentHp: number;
  maxHp: number;
  isDefeated: boolean;
  combatantType: string;
  isAiControlled: boolean;
  profileId: string;
  profileName: string;
  movementRange: number;
  maxAp: number;
  status: string;
  bleedoutRoundsLeft: number;
  abilities: AbilityDto[] | null;
  cooldowns: { [key: string]: number } | null;
  conditions: ActiveConditionDto[] | null;
  baseMovementRange: number;
  baseMaxAp: number;
  blocks: ConditionBlockDto[] | null;
  opportunityAttacks: boolean;
  leyAffinities: LeyAffinityDto[] | null;
  visionRange: number;
  perception: number;
  position: PositionDto | null;
  isHidden: boolean;
  traits: TraitDto[] | null;
  apCosts: { [key: string]: number } | null;
  channelingPowerBonus: number;
  stamina: CombatantStaminaDto | null;
}

export interface PlayerLockedInPayload {
  characterName: string;
}

export interface AllLockedInPayload {
}

export interface PlayerPresenceChangedPayload {
  userId: string;
  displayName: string;
  characterId: string | null;
  isOnline: boolean;
}

export interface QuickBattlePresetDto {
  id: string;
  name: string;
  description: string;
}

export interface QuickBattleStartedResult {
  joinCode: string;
  campaignId: string;
  gameSessionId: string;
  presetId: string;
}

export interface RejoinSessionResult {
  joinCode: string;
  campaignId: string;
  gameSessionId: string;
  isGm: boolean;
  players: PlayerPresenceChangedPayload[];
  quickBattlePresetId: string | null;
  encounter: EncounterSnapshot | null;
}

export interface EncounterSnapshot {
  started: EncounterStartedPayload;
  planning: PlanningPhaseStartedPayload;
  roundPhase: string;
  planningTimerExpiresAt: string | null;
  myPlans: { [key: string]: PlannedActionArray };
  lockedInNames: string[];
}

export interface ResolutionPayload {
  ticks: TickResult[];
  newRoundNumber: number;
  defeatedCombatantIds: string[];
  updatedCombatants: PlanningCombatantDto[];
  queues: CombatantQueueDto[];
  endOfRound: BleedoutResultDto[];
  revivedCombatantIds: string[] | null;
  expiredConditions: ExpiredConditionDto[] | null;
  periodic: PeriodicResultDto[] | null;
  unusedReactions: UnusedReactionDto[] | null;
  fogged: boolean;
  staminaRecovered: StaminaRecoveredDto[] | null;
}

export interface StaminaRecoveredDto {
  combatantId: string;
  combatantName: string;
  amount: number;
  stamina: number;
  feedText: string;
}

export interface StaminaChangeDto {
  combatantId: string;
  combatantName: string;
  before: number;
  stamina: number;
  winded: boolean;
  staggered: boolean;
  feedText: string | null;
}

export interface UnusedReactionDto {
  combatantId: string;
  combatantName: string;
  abilityId: string;
  abilityName: string;
  feedText: string;
}

export interface BleedoutResultDto {
  combatantId: string;
  combatantName: string;
  roundsLeft: number;
  died: boolean;
  feedText: string;
}

export interface CombatantQueueDto {
  combatantId: string;
  combatantName: string;
  maxAp: number;
  actions: QueuedActionDto[];
}

export interface QueuedActionDto {
  type: string;
  apCost: number;
  targetCombatantId: string | null;
  targetCell: PositionDto | null;
  abilityId: string | null;
  targetCombatantIds: string[] | null;
  tick: number | null;
}

export interface TickResult {
  tickIndex: number;
  movements: MovementResult[];
  attacks: AttackResult[];
  effects: EffectResult[];
  abilityUses: AbilityUseResult[] | null;
  heals: HealResult[] | null;
  conditions: ConditionResult[] | null;
  blocked: BlockedActionResult[] | null;
  reactions: ReactionResult[] | null;
  watching: WatchingResult[] | null;
  sightings: SightingDto[] | null;
  callOuts: CallOutResult[] | null;
  hides: HideResult[] | null;
  revealed: RevealedResult[] | null;
  spotted: SpottedResult[] | null;
  stamina: StaminaChangeDto[] | null;
  escapes: EscapeResultDto[] | null;
}

export interface EscapeResultDto {
  combatantId: string;
  combatantName: string;
  wastedReason: string | null;
  feedText: string;
}

export interface HideResult {
  combatantId: string;
  combatantName: string;
  success: boolean;
  seenById: string | null;
  seenByName: string | null;
  feedText: string;
}

export interface RevealedResult {
  combatantId: string;
  combatantName: string;
  step: number;
  feedText: string;
}

export interface SpottedResult {
  hiddenId: string;
  hiddenName: string;
  spotterId: string | null;
  spotterName: string | null;
  roll: number | null;
  perception: number;
  automatic: boolean;
  feedText: string;
}

export interface CallOutResult {
  callerId: string;
  callerName: string;
  reported: ReportedEnemyDto[];
  feedText: string;
}

export interface ReportedEnemyDto {
  combatantId: string;
  name: string;
  position: PositionDto;
  status: string;
}

export interface SightingDto {
  combatantId: string;
  combatantName: string;
  position: PositionDto;
  steps: number[];
  seenAfterMovement: boolean;
}

export interface ReactionResult {
  reactorId: string | null;
  reactorName: string | null;
  triggerId: string | null;
  triggerName: string | null;
  kind: string;
  abilityId: string | null;
  abilityName: string | null;
  step: number;
  attack: AttackResult | null;
  feedText: string;
}

export interface WatchingResult {
  combatantId: string;
  combatantName: string;
  abilityId: string;
  abilityName: string;
  feedText: string;
}

export interface BlockedActionResult {
  combatantId: string;
  combatantName: string;
  actionType: string;
  abilityId: string | null;
  conditionId: string;
  conditionName: string;
  block: string;
  feedText: string;
}

export interface HealResult {
  healerId: string | null;
  healerName: string | null;
  targetId: string | null;
  targetName: string | null;
  abilityId: string;
  amount: number;
  targetNewHp: number;
  revived: boolean;
  targetStatus: string;
  wastedReason: string | null;
  feedText: string;
  channelingHealing: number;
}

export interface MovementResult {
  combatantId: string;
  combatantName: string;
  path: PositionDto[];
  finalPosition: PositionDto | null;
  wasBlocked: boolean;
  blockedByCombatantId: string | null;
  abilityId: string | null;
  stopReason: string;
  disengaging: boolean;
  pathSteps: number[] | null;
}

export interface AttackResult {
  attackerId: string | null;
  attackerName: string | null;
  targetId: string | null;
  targetName: string | null;
  attackType: string;
  hit: boolean;
  damage: number;
  targetNewHp: number;
  targetDefeated: boolean;
  wasted: boolean;
  feedText: string;
  roll: AttackRollDto | null;
  wastedReason: string | null;
  targetStatus: string;
  finishingBlow: boolean;
  abilityId: string | null;
  moveBonus: number;
  conditionDamage: number;
  interceptedFromId: string | null;
  channelingDamage: number;
  traitDamage: number;
  traitDamageName: string | null;
  ambushDamage: number;
  defended: string | null;
  staminaDamage: number;
  windedDamage: number;
  damageAbsorbed: number;
}

export interface AttackRollDto {
  d20: number;
  accuracy: number;
  targetDodge: number;
  conditionAccuracy: number;
  conditionDodge: number;
  reactionDodge: number;
  channelingAccuracy: number;
  channelingDodge: number;
  heightAccuracy: number;
  ambushAccuracy: number;
  traitAccuracy: number;
  traitDodge: number;
  traitAccuracyName: string | null;
  traitDodgeName: string | null;
}

export interface EffectResult {
  combatantId: string;
  effectType: string;
  description: string;
  targetCombatantId: string | null;
  wastedReason: string | null;
}

export const HubEvents = {
  Events: {
    PlayerPresenceChanged: 'PlayerPresenceChanged',
    EncounterStarted: 'EncounterStarted',
    PlanningPhaseStarted: 'PlanningPhaseStarted',
    PlayerLockedIn: 'PlayerLockedIn',
    AllLockedIn: 'AllLockedIn',
    ActionRejected: 'ActionRejected',
    CombatantDefeated: 'CombatantDefeated',
    EncounterEnded: 'EncounterEnded',
    ResolutionCompleted: 'ResolutionCompleted',
    MonsterAdded: 'MonsterAdded',
  },
  Methods: {
    JoinSession: 'JoinSession',
    StartEncounter: 'StartEncounter',
    PlanAction: 'PlanAction',
    LockIn: 'LockIn',
    ForceResolve: 'ForceResolve',
    AddMonster: 'AddMonster',
    PlanEnemyAction: 'PlanEnemyAction',
    LockInEnemies: 'LockInEnemies',
    GetQuickBattlePresets: 'GetQuickBattlePresets',
    StartQuickBattle: 'StartQuickBattle',
    AbandonEncounter: 'AbandonEncounter',
    RejoinSession: 'RejoinSession',
  },
} as const;
