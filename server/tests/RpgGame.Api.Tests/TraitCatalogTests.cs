using RpgGame.Api.Classes;
using RpgGame.Api.CombatProfiles;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

/// <summary>The trait catalog (H2.1, SPRINT_H2_1 T1–T3): loading, the two kinds, validation and mapping to the rules engine.</summary>
public class TraitCatalogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("traits-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string json)
    {
        var path = Path.Combine(_dir, "traits.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void ShippedTraits_Load_WithDescriptions()
    {
        var traits = TestProfiles.Catalog.Classes.Traits;
        Assert.Contains(traits.All, t => t.Id == "keen_eyes");
        Assert.All(traits.All, t => Assert.False(string.IsNullOrWhiteSpace(t.Description)));

        var keen = traits.Find("keen_eyes")!;
        Assert.Equal(1, keen.Kind);
        Assert.Equal(new Dictionary<string, int> { ["visionRange"] = 2, ["perception"] = 1 }, keen.Profile);

        var unyielding = traits.Find("unyielding")!;
        Assert.Equal(new Dictionary<string, int> { ["hp"] = 3 }, unyielding.ProfilePerLevel);
    }

    [Fact]
    public void ShippedLastStand_IsAnAlwaysOnStandIn_ThatMapsToTheRulesEngine()
    {
        var lastStand = TestProfiles.Catalog.Classes.Traits.Find("last_stand")!;
        Assert.Equal(2, lastStand.Kind);
        Assert.True(lastStand.StandIn);

        var values = lastStand.ToValues();
        var profile = CombatProfileMapping.ToRules(new() { MaxHp = 20, BaseDamage = "d6", Traits = [values] });
        var trait = Assert.Single(profile.AlwaysOn);
        Assert.Equal(("last_stand", "Last Stand"), (trait.Id, trait.Name));
        Assert.Equal(new DamageTakenModifier(Flat: -1), trait.Modifiers.DamageTaken);
    }

    [Fact]
    public void ShippedHookTraits_SetTheirProfileValues() // SPRINT_H2_1 T5–T8
    {
        var traits = TestProfiles.Catalog.Classes.Traits;
        Assert.DoesNotContain(traits.All, t => t.ComingSoon); // all four signature hooks are built
        Assert.Equal(new Dictionary<string, int> { ["stabilize"] = 1 }, traits.Find("field_medic")!.Hook!.ApCosts);
        Assert.Equal(new Dictionary<string, int> { ["disengage"] = 1 }, traits.Find("relentless")!.Hook!.ApCosts);
        Assert.Equal(new Dictionary<string, int> { ["disengage"] = 1 }, traits.Find("slippery")!.Hook!.ApCosts);
        Assert.Equal(1, traits.Find("ley_touched")!.Hook!.ChannelingPowerBonus);
        Assert.Equal((2, 2), (traits.Find("ambusher")!.Hook!.AmbushAccuracy, traits.Find("ambusher")!.Hook!.AmbushDamage));
        Assert.All(new[] { "field_medic", "relentless", "slippery", "ley_touched", "ambusher" },
            id => Assert.Equal((3, false), (traits.Find(id)!.Kind, traits.Find(id)!.StandIn)));

        // Bloodlust: always on, behind its gate, mapped to the rules engine.
        var bloodlust = traits.Find("bloodlust")!;
        Assert.Equal((2, TraitGates.BelowHalfHp), (bloodlust.Kind, bloodlust.Gate));
        var trait = Assert.Single(CombatProfileMapping.ToRules(new() { MaxHp = 20, BaseDamage = "d6", Traits = [bloodlust.ToValues()] }).AlwaysOn);
        Assert.Equal(TraitGate.BelowHalfHp, trait.Gate);
    }

    [Fact]
    public void ComingSoonTrait_LoadsWithNoEffect()
    {
        var t = Assert.Single(TraitCatalog.Load(Write("""{ "traits": [ { "id": "x", "name": "X", "description": "Later. (Coming soon.)", "comingSoon": true } ] }""")));
        Assert.Equal((0, true), (t.Kind, t.ComingSoon));
    }

    [Fact]
    public void ProfileModifierTraits_AreListedButNeverReachTheRulesEngine()
    {
        var keen = TestProfiles.Catalog.Classes.Traits.Find("keen_eyes")!.ToValues();
        Assert.Null(keen.Modifiers);
        Assert.Empty(CombatProfileMapping.ToRules(new() { MaxHp = 20, BaseDamage = "d6", Traits = [keen] }).AlwaysOn);
    }

    [Theory]
    [InlineData("""{ "name": "X", "description": "d", "profile": { "hp": 1 } }""", "'id' is required")]
    [InlineData("""{ "id": "x", "description": "d", "profile": { "hp": 1 } }""", "'name' is required")]
    [InlineData("""{ "id": "x", "name": "X", "profile": { "hp": 1 } }""", "'description' is required")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d" }""", "give exactly one kind")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "profile": { "hp": 1 }, "modifiers": { "dodge": 1 } }""", "give exactly one kind")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "profile": { "hpp": 1 } }""", "unknown field 'hpp'")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "profile": { "damage": 1 } }""", "unknown field 'damage'")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "profile": { "hp": 0 } }""", "must change something")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "profile": { "hp": 99 } }""", "between -50 and 50")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "modifiers": { "movement": 1 } }""", "can't change movement or AP")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "modifiers": { "ap": 1 } }""", "can't change movement or AP")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "modifiers": { "periodic": { "kind": "heal", "bonus": 1 } } }""", "periodic")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "modifiers": { "blocks": ["all"] } }""", "can't block")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "modifiers": { "healingDone": 1 } }""", "only for ley affinities")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "modifiers": {} }""", "must change something")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "modifiers": { "dodge": 1, "attackKind": "thrown" } }""", "'attackKind' must be")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "hook": {} }""", "'hook' must set something")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "hook": { "apCosts": { "ability": 1 } } }""", "'hook.apCosts': 'ability' isn't a basic action")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "hook": { "apCosts": { "stabilize": 11 } } }""", "'hook.apCosts': 'stabilize' must be between 0 and 10")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "hook": { "channelingPowerBonus": 5 } }""", "'hook.channelingPowerBonus' must be between 0 and 4")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "hook": { "ambushDamage": -1 } }""", "'hook.ambushDamage' must be between 0 and 10")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "hook": { "ambushAccuracy": 2 }, "standIn": true }""", "drop 'standIn'")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "hook": { "ambushAccuracy": 2 }, "profile": { "hp": 1 } }""", "give exactly one kind")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "comingSoon": true, "hook": { "ambushAccuracy": 2 } }""", "a 'comingSoon' trait has no effect yet")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "profile": { "hp": 1 }, "gate": "below_half_hp" }""", "'gate' is only for always-on 'modifiers'")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "modifiers": { "dodge": 1 }, "gate": "bloodied" }""", "'gate' must be one of always, below_half_hp")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "world": {} }""", "world traits (kind 4)")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "comingSoon": true, "profile": { "hp": 1 } }""", "a 'comingSoon' trait has no effect yet")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "comingSoon": true, "modifiers": { "dodge": 1 } }""", "a 'comingSoon' trait has no effect yet")]
    [InlineData("""{ "id": "x", "name": "X", "description": "d", "comingSoon": true, "standIn": true }""", "either 'comingSoon'")]
    public void BrokenTrait_FailsWithTheFileAndTrait(string trait, string expected)
    {
        var path = Write($$"""{ "traits": [ {{trait}} ] }""");
        var ex = Assert.Throws<InvalidDataException>(() => TraitCatalog.Load(path));
        Assert.Contains("traits.json", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void DuplicateIds_AreRejected()
    {
        var path = Write("""
            { "traits": [ { "id": "x", "name": "X", "description": "d", "profile": { "hp": 1 } },
                          { "id": "x", "name": "Y", "description": "d", "profile": { "hp": 2 } } ] }
            """);
        Assert.Contains("'x'", Assert.Throws<InvalidDataException>(() => TraitCatalog.FromFile(path)).Message);
    }

    [Fact]
    public void AlwaysOnTrait_KeepsItsAttackKindFilter()
    {
        var path = Write("""
            { "traits": [ { "id": "edge", "name": "Edge", "description": "d", "modifiers": { "damageDealt": 2, "attackKind": "melee" } } ] }
            """);
        var edge = TraitCatalog.FromFile(path).Find("edge")!;
        Assert.Equal(("melee", 2), (edge.Modifiers!.AttackKind, edge.Modifiers.DamageDealt));
    }
}
