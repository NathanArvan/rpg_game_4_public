using RpgGame.Api.Contracts.Classes;
using RpgGame.Api.Contracts.CombatProfiles;

namespace RpgGame.Api.Contracts.Characters;

/// <summary>
/// A persistent character (H2.1, SPRINT_H2_1 P2): its class, level and choices, what battles have left on it, and the
/// profile they build.
/// </summary>
/// <param name="Choices">Level (as a string key) → option id; levels left out took their first option.</param>
/// <param name="Injuries">0–3; each takes 10% off max HP until a rest.</param>
/// <param name="MaxHp">The built max HP, injuries included.</param>
/// <param name="UninjuredMaxHp">The max HP with no injuries, so the screen can say what the injuries cost.</param>
/// <param name="CurrentHp">HP now: the stored HP, or <see cref="MaxHp"/> when full.</param>
/// <param name="Profile">The built combat profile (numbers and abilities).</param>
/// <param name="Traits">The character's traits, its choices included.</param>
/// <param name="ActiveEncounterId">The active encounter it's fighting in, if any (P5: at most one).</param>
public record CharacterDto(
    Guid Id,
    string Name,
    string ClassId,
    string ClassName,
    int Level,
    int Xp,
    IReadOnlyDictionary<string, string> Choices,
    int Injuries,
    int MaxHp,
    int UninjuredMaxHp,
    int CurrentHp,
    CombatProfileDto Profile,
    IReadOnlyList<ClassTraitDto> Traits,
    Guid? ActiveEncounterId);
