namespace RpgGame.Api.Contracts.Hub;

/// <param name="Abilities">The combatant's ability loadout (3B.3).</param>
/// <param name="Conditions">Conditions on the combatant (3B.4).</param>
/// <param name="OpportunityAttacks">Strikes enemies that step out of its reach (3B.6).</param>
/// <param name="VisionRange">How far it sees, in cells (3C): the client draws the fog from its allies' vision.</param>
/// <param name="Perception">Spotting bonus (3C PR 4): d20 + it ≥ 15 spots a Hidden enemy in sight.</param>
/// <param name="IsHidden">Hidden from its enemies (3C PR 4). Only its own side and the GM are ever sent a Hidden combatant.</param>
/// <param name="Traits">Class traits (H2.1, SPRINT_H2_1 T4); empty for profile combatants.</param>
public record CombatantDto(
    string Id,
    string UserId,
    string CharacterId,
    string CharacterName,
    int CurrentHp,
    int MaxHp,
    string CombatantType = "player",
    bool IsAiControlled = false,
    string ProfileId = "",
    string ProfileName = "",
    int MovementRange = 6,
    int MaxAp = 4,
    IReadOnlyList<AbilityDto>? Abilities = null,
    IReadOnlyList<ActiveConditionDto>? Conditions = null,
    bool OpportunityAttacks = true,
    IReadOnlyList<LeyAffinityDto>? LeyAffinities = null,
    int VisionRange = 8,
    int Perception = 0,
    bool IsHidden = false,
    IReadOnlyList<TraitDto>? Traits = null);
