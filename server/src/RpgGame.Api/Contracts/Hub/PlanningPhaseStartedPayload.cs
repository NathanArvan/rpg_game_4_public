namespace RpgGame.Api.Contracts.Hub;

/// <param name="ApCosts">AP cost per action type, keyed by wire type ("move", "melee_attack", …) (3B.2). "call_out" only in an
/// encounter where allies Call Out (3C.2).</param>
/// <param name="Intel">The receiver's last known enemy positions (3C.2, SPRINT_3C S4, S7): enemies they no longer see, where
/// they were last seen or reported. Null for the GM and when fog of war is off.</param>
/// <param name="StaminaRules">The battle is played with the stamina rules; null (the usual case) without. Its AP costs then don't
/// list "defend".</param>
public record PlanningPhaseStartedPayload(
    int RoundNumber,
    int PlanningTimerDurationSeconds,
    IReadOnlyList<PlanningCombatantDto> Combatants,
    Dictionary<string, int> ApCosts,
    IReadOnlyList<IntelDto>? Intel = null,
    StaminaRulesDto? StaminaRules = null);

/// <summary>The stamina rules' shared numbers (stamina prototype, SPRINT_STAMINA_PROTOTYPE T1, P4).</summary>
public record StaminaRulesDto(
    int AttackCost, int Recovery, int RecoveryPerAp, int DebtLimit, int BaseDefence, int WindedDamage);

/// <summary>A combatant's stamina values with the stamina rules (T2, P4). Public, enemies' included (SM17).</summary>
/// <param name="Current">Can be below 0 (debt); 0 or less is Winded.</param>
/// <param name="Defence">An attack at or over it is a clean hit; from the base defence up to it, it's dodged or blocked.</param>
/// <param name="DefenceKind">"dodge" or "block".</param>
public record CombatantStaminaDto(
    int Current,
    int Max,
    int Defence,
    string DefenceKind,
    int DodgeCost,
    int BlockValue,
    bool BlocksRanged,
    int Poise,
    int Armour,
    int Impact);

/// <summary>
/// A last known enemy position (3C.2, SPRINT_3C S4): drawn as a faded ghost token, "Last seen round 3" or "Reported by
/// Kestrel, round 3". It goes when the enemy is seen again, its cell is seen empty, or after 3 rounds.
/// </summary>
/// <param name="Round">The round it was gathered in.</param>
/// <param name="Tick">0-based tick of that round.</param>
/// <param name="Source">"seen" or "reported".</param>
/// <param name="ReporterName">Who called it out, for "reported".</param>
/// <param name="Targetable">Gathered in the round just played, so it can be targeted this planning phase (S5); the attack is
/// checked against where the enemy really is when it resolves.</param>
public record IntelDto(
    string CombatantId,
    string Name,
    PositionDto Cell,
    int Round,
    int Tick,
    string Source,
    string? ReporterName,
    bool Targetable);

/// <param name="IsDefeated">Out of the fight: downed, stable, dead or escaped.</param>
/// <param name="Status">"standing", "downed", "stable", "dead" (3B.5) or "escaped" (SPRINT_H2_2 E5).</param>
/// <param name="BleedoutRoundsLeft">While downed: rounds left before bleeding out.</param>
/// <param name="Abilities">The combatant's ability loadout (3B.3).</param>
/// <param name="Cooldowns">Abilities on cooldown at the start of this planning phase: id → rounds left (3B.3).</param>
/// <param name="Conditions">Conditions on the combatant at the start of this planning phase (3B.4).</param>
/// <param name="MovementRange">Cells of movement this round: the profile's, changed by conditions (3B.4 PR 3).</param>
/// <param name="MaxAp">AP this round: the profile's, changed by conditions (3B.4 PR 3).</param>
/// <param name="BaseMovementRange">The profile's movement range, before conditions.</param>
/// <param name="BaseMaxAp">The profile's AP, before conditions.</param>
/// <param name="Blocks">What the combatant's conditions stop it doing this round (3B.4 PR 3).</param>
/// <param name="OpportunityAttacks">Strikes enemies that step out of its reach (3B.6): the client's threat preview reads it.</param>
/// <param name="VisionRange">How far it sees, in cells (3C): the client draws the fog from its allies' vision.</param>
/// <param name="Perception">Spotting bonus (3C PR 4): d20 + it ≥ 15 spots a Hidden enemy in sight.</param>
/// <param name="Position">Where it stands (3C PR 2): an enemy that came into view without moving is placed from this. Null
/// off the map.</param>
/// <param name="IsHidden">Hidden from its enemies (3C PR 4). Only its own side and the GM are ever sent a Hidden combatant.</param>
/// <param name="Traits">Class traits (H2.1, SPRINT_H2_1 T4); empty for profile combatants.</param>
/// <param name="ApCosts">This combatant's own AP costs, by wire type, only where they differ from the phase's
/// <c>apCosts</c> (a trait hook, SPRINT_H2_1 T6: Field Medic's <c>stabilize</c> 1); the client merges them over it. Null = none.</param>
/// <param name="ChannelingPowerBonus">Added to a ley cell's power while it Channels, at most 4 (SPRINT_H2_1 T7: Ley-Touched).</param>
/// <param name="Stamina">Only with the stamina rules.</param>
public record PlanningCombatantDto(
    string Id,
    string UserId,
    string CharacterName,
    int CurrentHp,
    int MaxHp,
    bool IsDefeated,
    string CombatantType = "player",
    bool IsAiControlled = false,
    string ProfileId = "",
    string ProfileName = "",
    int MovementRange = 6,
    int MaxAp = 4,
    string Status = "standing",
    int BleedoutRoundsLeft = 0,
    IReadOnlyList<AbilityDto>? Abilities = null,
    Dictionary<string, int>? Cooldowns = null,
    IReadOnlyList<ActiveConditionDto>? Conditions = null,
    int BaseMovementRange = 6,
    int BaseMaxAp = 4,
    IReadOnlyList<ConditionBlockDto>? Blocks = null,
    bool OpportunityAttacks = true,
    IReadOnlyList<LeyAffinityDto>? LeyAffinities = null,
    int VisionRange = 8,
    int Perception = 0,
    PositionDto? Position = null,
    bool IsHidden = false,
    IReadOnlyList<TraitDto>? Traits = null,
    Dictionary<string, int>? ApCosts = null,
    int ChannelingPowerBonus = 0,
    CombatantStaminaDto? Stamina = null);
