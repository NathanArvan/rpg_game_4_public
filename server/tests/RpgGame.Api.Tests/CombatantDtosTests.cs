using RpgGame.Api.Progression;
using RpgGame.Api.Services;
using RpgGame.Domain.Entities;

namespace RpgGame.Api.Tests;

/// <summary>Planning rows (<see cref="CombatantDtos.Planning"/>): the trait hook values the client needs (H2.1, SPRINT_H2_1 T6, T7).</summary>
public class CombatantDtosTests
{
    private static EncounterCombatant Combatant(string classId) => new()
    {
        Id = Guid.NewGuid(), UserId = "u", CharacterName = "Hero", CombatantType = "player",
        Profile = CharacterBuild.Build(BuildInput.Of(classId, 1), TestProfiles.Catalog.Classes),
    };

    [Fact]
    public void FieldMedic_SendsItsOwnStabilizeCost_OnlyTheOverride()
    {
        var row = CombatantDtos.Planning(Combatant("mystic"), currentHp: 16);
        Assert.Equal(new Dictionary<string, int> { ["stabilize"] = 1 }, row.ApCosts);
        Assert.Equal(0, row.ChannelingPowerBonus);
    }

    [Fact]
    public void LeyTouched_SendsItsPowerBonus()
    {
        var row = CombatantDtos.Planning(Combatant("arcanist"), currentHp: 12);
        Assert.Equal(1, row.ChannelingPowerBonus);
        Assert.Null(row.ApCosts);
    }
}
