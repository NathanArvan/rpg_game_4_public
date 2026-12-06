namespace RpgGame.Api.Contracts.Hub;

/// <param name="ApCosts">AP cost per action type, keyed by wire type ("move", "melee_attack", …) (3B.2).</param>
public record PlanningPhaseStartedPayload(
    int RoundNumber,
    int PlanningTimerDurationSeconds,
    IReadOnlyList<PlanningCombatantDto> Combatants,
    Dictionary<string, int> ApCosts);

/// <param name="IsDefeated">Out of the fight: downed, stable or dead.</param>
/// <param name="Status">"standing", "downed", "stable" or "dead" (3B.5).</param>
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
/// <param name="Perception">Spotting bonus (3C PR 4); 0 until then.</param>
/// <param name="Position">Where it stands (3C PR 2): an enemy that came into view without moving is placed from this. Null
/// off the map.</param>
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
    PositionDto? Position = null);
