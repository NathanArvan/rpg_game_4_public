using RpgGame.Api.Contracts.CombatProfiles;

namespace RpgGame.Api.Contracts.Classes;

/// <summary>
/// A class for the class picker (H2.1, SPRINT_H2_1 K1, P3), served by GET /api/classes: what it is and what it does at level 1.
/// </summary>
/// <param name="PrimaryAccuracy">"melee" or "ranged": the accuracy that grows at levels 3, 6 and 9.</param>
/// <param name="Profile">The level-1 build (base values plus level-1 traits), with its abilities.</param>
/// <param name="Traits">Level-1 traits.</param>
/// <param name="LeyAffinities">The class's ley affinity.</param>
/// <param name="Proficiencies">Weapon and armour categories (used from H2.3).</param>
public record ClassSummaryDto(
    string Id,
    string Name,
    string Role,
    string Description,
    string PrimaryAccuracy,
    CombatProfileDto Profile,
    IReadOnlyList<ClassTraitDto> Traits,
    IReadOnlyList<ClassAffinityDto> LeyAffinities,
    ClassProficienciesDto Proficiencies);

/// <param name="StandIn">A later rule hook shipped as a stand-in (SPRINT_H2_1 T2); the client shows it in dev builds only.</param>
/// <param name="ComingSoon">A rule hook not built yet, with no stand-in: it does nothing for now (SPRINT_H2_1 K6).</param>
public record ClassTraitDto(string Id, string Name, string Description, bool StandIn, bool ComingSoon);

public record ClassAffinityDto(string Id, string Name, string Description);

public record ClassProficienciesDto(IReadOnlyList<string> Weapons, IReadOnlyList<string> Armour);
