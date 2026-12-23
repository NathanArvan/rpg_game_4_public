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

export interface AuthResponse {
  token?: string | null;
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

export interface TokenRequest {
  username?: string | null;
  password?: string | null;
}

export interface UpdateCharacterRequest {
  name?: string | null;
}
