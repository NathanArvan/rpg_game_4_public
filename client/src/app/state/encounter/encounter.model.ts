import { AbilityDto, CharacterResultDto, CombatantStaminaDto, StaminaRulesDto, ActiveConditionDto, ConditionBlockDto, IntelDto, LeyAffinityDto, PlannedActionEntry, TickResult, TraitDto } from '../../contracts/hub-contracts.generated';

/** Where a combatant stands in the fight (3B.5; escaped: off the map, SPRINT_H2_2 E4). Anyone not standing is out of the fight. */
export type CombatantStatus = 'standing' | 'downed' | 'stable' | 'dead' | 'escaped';

export function toStatus(wire: string | null | undefined, isDefeated = false): CombatantStatus {
  return wire === 'standing' || wire === 'downed' || wire === 'stable' || wire === 'dead' || wire === 'escaped'
    ? wire
    : isDefeated ? 'dead' : 'standing';
}

export interface Combatant {
  id: string;
  userId: string;
  characterId: string;
  characterName: string;
  currentHp: number;
  maxHp: number;
  /** Out of the fight: downed, stable or dead. */
  isDefeated: boolean;
  status: CombatantStatus;
  /** While downed: rounds left before bleeding out. */
  bleedoutRoundsLeft: number;
  combatantType: 'player' | 'monster';
  /** Planned and locked in by the server's enemy AI each round. */
  isAiControlled: boolean;
  /** Combat profile display name, e.g. "Bruiser" (empty for combatants from before profiles). */
  profileName: string;
  /** Cells moved this round (shared by all of the round's moves): the profile's, changed by conditions (3B.4). */
  movementRange: number;
  /** Action points this round (3B.2): the profile's, changed by conditions (3B.4). */
  maxAp: number;
  /** The profile's movement range, before conditions. */
  baseMovementRange: number;
  /** The profile's AP, before conditions. */
  baseMaxAp: number;
  /** What the combatant's conditions stop it doing this round (3B.4 PR 3): 'all' (skips the round) or 'move'. */
  blocks: ConditionBlockDto[];
  /** Ability loadout (3B.3). */
  abilities: AbilityDto[];
  /** Abilities on cooldown: ability id → rounds left before it can be planned again (3B.3). */
  cooldowns: Record<string, number>;
  /** Conditions on the combatant (3B.4), in the order they were applied. */
  conditions: ActiveConditionDto[];
  /** Strikes enemies that step out of its reach (3B.6): the move preview's threats. */
  opportunityAttacks: boolean;
  /** Ley affinities (3M.5): what Channeling a ley cell does for it (public for everyone until 3C). */
  leyAffinities: LeyAffinityDto[];
  /** How far it sees, in cells (3C): with fog of war the client fogs what its side's characters don't see. */
  visionRange: number;
  /** Spotting bonus (3C PR 4): d20 + it ≥ 15 spots a Hidden enemy in sight at the end of a tick. */
  perception: number;
  /**
   * Hidden from its enemies (3C PR 4). The server sends a Hidden combatant only to its own side and the GM, so it's
   * always one of yours (drawn translucent with a Hidden chip) or, for the GM, a lurking enemy.
   */
  isHidden: boolean;
  /** Class traits (H2.1, SPRINT_H2_1 T4), for tooltips; empty for profile combatants. */
  traits: TraitDto[];
  /**
   * Its own AP costs where a trait hook changes them (SPRINT_H2_1 T6: Field Medic `stabilize` 1, Relentless / Slippery
   * `disengage` 1), merged over the phase's table by `costsFor`. Empty when none.
   */
  apCosts: Record<string, number>;
  /** Added to a ley cell's power while it Channels, at most 4 (SPRINT_H2_1 T7: Ley-Touched). */
  channelingPowerBonus: number;
  /** Stamina and defence values; null without the stamina rules (SPRINT_STAMINA_PROTOTYPE). */
  stamina: CombatantStaminaDto | null;
}

/** Vision range for a combatant whose server DTO doesn't carry one (SPRINT_3C V3). */
export const DEFAULT_VISION_RANGE = 8;

/** Movement range for a combatant whose server DTO doesn't carry one (the 3A default). */
export const DEFAULT_MOVEMENT_RANGE = 6;

/**
 * Whether this user plans for the combatant. Checking the type matters in Quick Battle, where the
 * user's ID is also on the enemy rows (the AI plans those).
 */
export function isControlledBy(c: Combatant, userId: string): boolean {
  return c.userId === userId && c.combatantType === 'player';
}

export interface EncounterOutcome {
  /** 'party' | 'enemy' | 'draw' | 'abandoned' (the GM ended it, H2.1 SPRINT_H2_1 P5) */
  winningSide: string;
  finalRoundNumber: number;
  /** Each persistent character's result (SPRINT_H2_1 R3): HP before and after, an injury for falling. */
  results: CharacterResultDto[];
}

export interface EncounterStateModel {
  encounterId: string | null;
  active: boolean;
  roundPhase: 'planning' | 'resolving' | 'between_rounds' | 'ended' | null;
  roundNumber: number;
  combatants: Combatant[];
  /** This user's plans for the current round, per combatant they control. */
  myPlannedActions: Record<string, PlannedActionEntry[]>;
  /** Which of this user's combatants they're planning for (several in Quick Battle). */
  selectedCombatantId: string | null;
  lockedInCombatantNames: string[];
  planningTimerExpiresAt: string | null;
  resolutionTicks: TickResult[];
  gmSelectedEnemyId: string | null;
  /** GM-planned queues for monsters this round. */
  enemyPlannedActions: Record<string, PlannedActionEntry[]>;
  /** AP cost per action type ("move", "melee_attack", …), from the server's planning payload. */
  apCosts: Record<string, number>;
  /** The stamina rules' numbers when this battle uses them (SPRINT_STAMINA_PROTOTYPE); null otherwise. */
  staminaRules: StaminaRulesDto | null;
  /**
   * Last known enemy positions (3C PR 3, SPRINT_3C S4): enemies this user no longer sees, where they were last seen or
   * reported, from the planning payload. Drawn as faded ghosts; a `targetable` one can be attacked this round (S5).
   */
  intel: IntelDto[];
  /**
   * The ability the next grid click uses (3B.3), for the character being planned for (or the
   * monster the GM is planning). Null: clicks queue moves and basic attacks.
   */
  armedAbilityId: string | null;
  outcome: EncounterOutcome | null;
}
