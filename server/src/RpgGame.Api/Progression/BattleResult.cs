using RpgGame.Api.Classes;
using RpgGame.Domain.Entities;
using RpgGame.Rules;

namespace RpgGame.Api.Progression;

/// <summary>What a battle leaves on one character (SPRINT_H2_1 R1), worked out from where it ended.</summary>
/// <param name="HpBefore">Its HP when the battle started (its saved HP against its max then).</param>
/// <param name="MaxHp">Its max HP now, after any injury.</param>
/// <param name="MaxHpLost">What the injury took off max HP; 0 without one.</param>
internal sealed record BattleResult(
    int HpBefore,
    int HpAfter,
    int MaxHp,
    int InjuriesBefore,
    int InjuriesAfter,
    int MaxHpLost)
{
    public int InjuriesGained => InjuriesAfter - InjuriesBefore;

    /// <summary>
    /// The result of ending a battle with <paramref name="hpLeft"/> HP and <paramref name="status"/> (SPRINT_H2_1 R1; CP14):
    /// standing, it keeps its HP; Downed, Stable or Dead, it gains an injury (at most 3 in all) and comes back up with at
    /// least 1 HP, capped at its new max. Pure: <paramref name="character"/> isn't changed (see <see cref="ApplyTo"/>).
    /// </summary>
    /// <exception cref="CharacterBuildException">The character's stored build can't be built.</exception>
    public static BattleResult Of(Character character, int hpLeft, CombatantStatus status, ClassCatalog classes)
    {
        var maxBefore = CharacterBuild.For(character, classes).MaxHp;
        var hpBefore = CharacterBuild.CurrentHp(character.CurrentHp, maxBefore);

        bool fell = status != CombatantStatus.Standing;
        var injuries = fell ? Math.Min(CharacterBuild.MaxInjuries, character.Injuries + 1) : character.Injuries;
        var maxAfter = injuries == character.Injuries
            ? maxBefore
            : CharacterBuild.Build(
                BuildInput.Of(character.ClassId, character.Level, character.Choices, injuries), classes).MaxHp;

        // Every write after a battle stores a number (P1), capped at the max and at least 1 (they come back up with 1).
        var hpAfter = Math.Clamp(hpLeft, 1, maxAfter);
        return new BattleResult(hpBefore, hpAfter, maxAfter, character.Injuries, injuries, maxBefore - maxAfter);
    }

    /// <summary>Writes the result onto the character row.</summary>
    public void ApplyTo(Character character)
    {
        character.CurrentHp = HpAfter;
        character.Injuries = InjuriesAfter;
    }
}
