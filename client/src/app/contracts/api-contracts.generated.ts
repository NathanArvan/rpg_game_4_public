/* eslint-disable */
/* tslint:disable */
// @ts-nocheck
/*
 * ---------------------------------------------------------------
 * ## THIS FILE WAS GENERATED VIA SWAGGER-TYPESCRIPT-API        ##
 * ##                                                           ##
 * ## AUTHOR: acacode                                           ##
 * ## SOURCE: https://github.com/acacode/swagger-typescript-api ##
 * ---------------------------------------------------------------
 */

export interface ActionStatsDto {
  id?: string | null;
  name?: string | null;
  /** @format int32 */
  uses?: number;
  /** @format int32 */
  rolled?: number;
  /** @format int32 */
  hits?: number;
  /** @format int32 */
  wasted?: number;
  /** @format int32 */
  damage?: number;
  /** @format int32 */
  healing?: number;
}

export interface AuthResponse {
  token?: string | null;
}

export interface BattleCombatantDto {
  id?: string | null;
  name?: string | null;
  side?: string | null;
  isMine?: boolean;
  unseen?: boolean;
  profileId?: string | null;
  profileName?: string | null;
  status?: string | null;
  /** @format int32 */
  startHp?: number | null;
  /** @format int32 */
  endHp?: number | null;
  /** @format int32 */
  maxHp?: number | null;
  stats?: BattleStatsDto;
  insights?: BattleInsightDto[] | null;
}

export interface BattleInsightDto {
  rule?: string | null;
  tone?: string | null;
  text?: string | null;
}

export interface BattleListDto {
  battles?: BattleSummaryDto[] | null;
  /** @format int32 */
  total?: number;
  /** @format int32 */
  page?: number;
  /** @format int32 */
  pageSize?: number;
}

export interface BattleReportDto {
  /** @format uuid */
  encounterId?: string;
  name?: string | null;
  presetId?: string | null;
  mapId?: string | null;
  mapName?: string | null;
  fogOfWar?: boolean;
  winningSide?: string | null;
  /** @format int32 */
  rounds?: number;
  /** @format date-time */
  startedAt?: string;
  /** @format date-time */
  endedAt?: string;
  combatants?: BattleCombatantDto[] | null;
  roundDetails?: BattleRoundDto[] | null;
}

export interface BattleRoundCombatantDto {
  id?: string | null;
  /** @format int32 */
  damageDealt?: number;
  /** @format int32 */
  damageTaken?: number;
  /** @format int32 */
  healingDone?: number;
  /** @format int32 */
  falls?: number;
}

export interface BattleRoundDto {
  /** @format int32 */
  roundNumber?: number;
  combatants?: BattleRoundCombatantDto[] | null;
}

export interface BattleStatsDto {
  /** @format int32 */
  attacksRolled?: number;
  /** @format int32 */
  hits?: number;
  /** @format double */
  expectedHits?: number;
  attacksWasted?: WastedCountDto[] | null;
  /** @format int32 */
  damageDealt?: number;
  /** @format int32 */
  overkill?: number;
  /** @format int32 */
  periodicDamage?: number;
  /** @format int32 */
  damageToAllies?: number;
  /** @format int32 */
  biggestHit?: number;
  /** @format int32 */
  fallsCaused?: number;
  /** @format int32 */
  finishingBlows?: number;
  /** @format double */
  d20Average?: number | null;
  d20Counts?: number[] | null;
  /** @format int32 */
  attacksAgainst?: number;
  /** @format int32 */
  missesAgainst?: number;
  /** @format double */
  expectedHitsAgainst?: number;
  /** @format int32 */
  damageTaken?: number;
  /** @format int32 */
  falls?: number;
  /** @format int32 */
  attacksIntercepted?: number;
  /** @format int32 */
  damageIntercepted?: number;
  /** @format int32 */
  healingDone?: number;
  /** @format int32 */
  overheal?: number;
  /** @format int32 */
  healingReceived?: number;
  /** @format int32 */
  revives?: number;
  /** @format int32 */
  stabilizes?: number;
  /** @format int32 */
  conditionsApplied?: number;
  /** @format int32 */
  conditionsResisted?: number;
  /** @format int32 */
  apAvailable?: number;
  /** @format int32 */
  apSpent?: number;
  /** @format int32 */
  apWasted?: number;
  /** @format int32 */
  actionsBlocked?: number;
  /** @format int32 */
  cellsMoved?: number;
  /** @format int32 */
  roundsStanding?: number;
  /** @format int32 */
  opportunityAttacksMade?: number;
  /** @format int32 */
  opportunityDamageDealt?: number;
  /** @format int32 */
  opportunityAttacksProvoked?: number;
  /** @format int32 */
  opportunityDamageTaken?: number;
  /** @format int32 */
  reactionsPrepared?: number;
  /** @format int32 */
  reactionsFired?: number;
  actions?: ActionStatsDto[] | null;
  swings?: SwingDto[] | null;
}

export interface BattleSummaryDto {
  /** @format uuid */
  encounterId?: string;
  name?: string | null;
  presetId?: string | null;
  mapId?: string | null;
  mapName?: string | null;
  winningSide?: string | null;
  /** @format int32 */
  rounds?: number;
  /** @format date-time */
  endedAt?: string;
  myCharacters?: string[] | null;
}

export interface CharacterDto {
  /** @format uuid */
  id?: string;
  name?: string | null;
  classId?: string | null;
  className?: string | null;
  /** @format int32 */
  level?: number;
  /** @format int32 */
  xp?: number;
  choices?: Record<string, string>;
  /** @format int32 */
  injuries?: number;
  /** @format int32 */
  maxHp?: number;
  /** @format int32 */
  uninjuredMaxHp?: number;
  /** @format int32 */
  currentHp?: number;
  profile?: CombatProfileDto;
  traits?: ClassTraitDto[] | null;
  /** @format uuid */
  activeEncounterId?: string | null;
}

export interface ClassAffinityDto {
  id?: string | null;
  name?: string | null;
  description?: string | null;
}

export interface ClassProficienciesDto {
  weapons?: string[] | null;
  armour?: string[] | null;
}

export interface ClassSummaryDto {
  id?: string | null;
  name?: string | null;
  role?: string | null;
  description?: string | null;
  primaryAccuracy?: string | null;
  profile?: CombatProfileDto;
  traits?: ClassTraitDto[] | null;
  leyAffinities?: ClassAffinityDto[] | null;
  proficiencies?: ClassProficienciesDto;
}

export interface ClassTraitDto {
  id?: string | null;
  name?: string | null;
  description?: string | null;
  standIn?: boolean;
  comingSoon?: boolean;
}

export interface CombatProfileAbilityDto {
  id?: string | null;
  name?: string | null;
  description?: string | null;
  /** @format int32 */
  apCost?: number;
  /** @format int32 */
  cooldown?: number;
}

export interface CombatProfileDto {
  id?: string | null;
  name?: string | null;
  description?: string | null;
  side?: string | null;
  /** @format int32 */
  maxHp?: number;
  /** @format int32 */
  movementRange?: number;
  /** @format int32 */
  speed?: number;
  /** @format int32 */
  meleeAccuracy?: number;
  /** @format int32 */
  rangedAccuracy?: number;
  /** @format int32 */
  dodge?: number;
  baseDamage?: string | null;
  /** @format int32 */
  maxAp?: number;
  abilities?: CombatProfileAbilityDto[] | null;
}

export interface CreateCampaignRequest {
  name?: string | null;
}

export interface CreateCampaignResponse {
  /** @format uuid */
  id?: string;
}

export interface CreateCharacterRequest {
  name?: string | null;
  classId?: string | null;
}

export interface MapSummaryDto {
  id?: string | null;
  name?: string | null;
  description?: string | null;
  /** @format int32 */
  width?: number;
  /** @format int32 */
  height?: number;
}

export interface ProblemDetails {
  type?: string | null;
  title?: string | null;
  /** @format int32 */
  status?: number | null;
  detail?: string | null;
  instance?: string | null;
  [key: string]: any;
}

export interface RegisterRequest {
  username?: string | null;
  displayName?: string | null;
  password?: string | null;
}

export interface StartSessionResponse {
  joinCode?: string | null;
  /** @format uuid */
  gameSessionId?: string;
}

export interface SwingDto {
  modifier?: string | null;
  /** @format int32 */
  hitsGained?: number;
  /** @format int32 */
  hitsLost?: number;
  /** @format int32 */
  hitsAvoided?: number;
  /** @format int32 */
  hitsSuffered?: number;
}

export interface TokenRequest {
  username?: string | null;
  password?: string | null;
}

export interface UpdateCharacterRequest {
  name?: string | null;
}

export interface WastedCountDto {
  reason?: string | null;
  /** @format int32 */
  count?: number;
}
