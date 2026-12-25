using RpgGame.Api.Abilities;
using RpgGame.Api.Classes;
using RpgGame.Api.CombatProfiles;
using RpgGame.Api.Progression;
using RpgGame.Domain.Entities;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

/// <summary>
/// <see cref="CharacterBuild"/> (H2.1, SPRINT_H2_1 K3): the level-1 rows of CLASSES_AND_PROGRESSION.md's summary table, one
/// golden level-10 profile per class, upgrades and slot order, default and bad choices, injuries.
/// </summary>
public class CharacterBuildTests
{
    private static ClassCatalog Classes => TestProfiles.Catalog.Classes;

    private static CombatProfileValues Build(string classId, int level, Dictionary<int, string>? choices = null, int injuries = 0) =>
        CharacterBuild.Build(BuildInput.Of(classId, level, choices, injuries), Classes);

    private static string Row(CombatProfileValues v) =>
        $"{v.MaxHp} {v.MovementRange} {v.Speed} {v.MeleeAccuracy}/{v.RangedAccuracy} {v.Dodge} {v.BaseDamage} {v.MaxAp} "
        + $"{v.VisionRange}/{v.Perception ?? 0} resist {v.ConditionResist ?? 0}";

    // ----- The summary table (CP "The classes"): HP, move, speed, melee / ranged, dodge, die, AP, vision / perception -----

    [Theory]
    [InlineData("vanguard", "Vanguard 1", "24 4 8 1/-2 10 d6 4 6/0 resist 25", new[] { "shield_bash", "intercept" }, "warden", "steadfast")]
    [InlineData("ranger", "Ranger 1", "14 6 11 0/2 12 d6 5 10/2 resist 0", new[] { "twin_shot", "mark" }, "marksman", "keen_eyes")]
    [InlineData("reaver", "Reaver 1", "22 5 9 2/-2 9 d8 4 6/0 resist 0", new[] { "power_strike", "charge" }, "ravager", "bloodlust")]
    [InlineData("rogue", "Rogue 1", "14 7 14 2/1 13 d4 5 8/3 resist 0", new[] { "hide", "envenom" }, "strider", "ambusher")]
    [InlineData("mystic", "Mystic 1", "16 5 10 0/0 11 d4 4 8/1 resist 0", new[] { "mend", "haste" }, "mender", "field_medic")]
    [InlineData("arcanist", "Arcanist 1", "12 5 10 -1/1 11 d4 4 8/0 resist 0", new[] { "firebolt", "sap" }, "adept", "ley_touched")]
    public void Level1_MatchesTheSummaryTable(string id, string name, string row, string[] abilities, string affinity, string trait)
    {
        var v = Build(id, 1);
        Assert.Equal((id, name), (v.ProfileId, v.ProfileName));
        Assert.Equal(row, Row(v));
        Assert.Equal(abilities, v.Abilities!.Select(a => a.Id));
        Assert.Equal([affinity], v.LeyAffinities!.Select(a => a.Id));
        Assert.Equal([trait], v.Traits!.Select(t => t.Id));
    }

    // ----- Golden level-10 profiles -----

    [Fact]
    public void Vanguard10_Golden()
    {
        var v = Build("vanguard", 10, new()
        {
            [2] = "power_strike", [4] = "trait:unyielding", [6] = "shield_bash_2", [8] = "second_wind", [10] = "trait:last_stand",
        });

        // HP 24 + 4 × 9 + Unyielding 3 × 9; melee +1 at 3, 6, 9; +1 AP at 5; +1 dodge at 8.
        Assert.Equal("Vanguard 10", v.ProfileName);
        Assert.Equal("87 4 8 4/-2 11 d6 5 6/0 resist 25", Row(v));
        Assert.Equal(["shield_bash_2", "intercept", "power_strike", "brace", "bulwark", "second_wind"], v.Abilities!.Select(a => a.Id));
        Assert.Equal(["steadfast", "unyielding", "last_stand"], v.Traits!.Select(t => t.Id));
        Assert.Equal(["warden"], v.LeyAffinities!.Select(a => a.Id));

        // Only Last Stand is always on; the others are in the numbers.
        Assert.Equal(["last_stand"], CombatProfileMapping.ToRules(v, "player").AlwaysOn.Select(t => t.Id));
    }

    [Fact]
    public void Ranger10_Golden()
    {
        var v = Build("ranger", 10, new()
        {
            [2] = "pinning_shot", [4] = "twin_shot_2", [6] = "affinity:strider", [8] = "aimed_shot", [10] = "volley_2",
        });

        // HP 14 + 2 × 9; ranged +1 at 3, 6, 9; +1 move, +1 dodge at 5; +1 dodge at 8; Keen Eyes on top of base vision 8 / perception 1.
        Assert.Equal("32 7 11 0/5 14 d6 5 10/2 resist 0", Row(v));
        Assert.Equal(["twin_shot_2", "mark", "pinning_shot", "overwatch", "volley_2", "aimed_shot"], v.Abilities!.Select(a => a.Id));
        Assert.Equal(["marksman", "strider"], v.LeyAffinities!.Select(a => a.Id));
        Assert.Equal(["keen_eyes"], v.Traits!.Select(t => t.Id));
        Assert.Empty(CombatProfileMapping.ToRules(v, "player").AlwaysOn);
    }

    [Fact]
    public void Reaver10_Golden()
    {
        var v = Build("reaver", 10, new()
        {
            [2] = "brace", [4] = "power_strike_2", [6] = "sunder", [8] = "cleave_2", [10] = "trait:executioner",
        });

        // HP 22 + 4 × 9; melee +1 at 3, 6, 9; +1 AP at 5; +1 dodge at 8.
        Assert.Equal("58 5 9 5/-2 10 d8 5 6/0 resist 0", Row(v));
        Assert.Equal(["power_strike_2", "charge", "brace", "cleave_2", "sunder", "rampage"], v.Abilities!.Select(a => a.Id));
        Assert.Equal(["bloodlust", "executioner"], v.Traits!.Select(t => t.Id));
        // Bloodlust is always on behind its below-half-HP gate (PR 2b); Executioner's stand-in always.
        var alwaysOn = CombatProfileMapping.ToRules(v, "player").AlwaysOn;
        Assert.Equal([("bloodlust", TraitGate.BelowHalfHp), ("executioner", TraitGate.Always)], alwaysOn.Select(t => (t.Id, t.Gate)));
        Assert.Null(v.ApCosts); // Relentless (the level-8 alternative) wasn't picked
    }

    [Fact]
    public void Rogue10_Golden()
    {
        var v = Build("rogue", 10, new()
        {
            [2] = "parry", [4] = "trait:light_footed", [6] = "trait:slippery", [8] = "shadowstep", [10] = "vanish_2",
        });

        // HP 14 + 2 × 9; +1 move, +1 dodge at 5, Light-Footed +1 move; +1 dodge at 8. Slippery is a hook: Disengage 1 AP.
        Assert.Equal("32 9 14 5/1 15 d4 5 8/3 resist 0", Row(v));
        // Shadowstep takes Dash's slot (gained at 3), Vanish II takes Vanish's.
        Assert.Equal(["hide", "envenom", "parry", "shadowstep", "vanish_2"], v.Abilities!.Select(a => a.Id));
        Assert.Equal(["ambusher", "light_footed", "slippery"], v.Traits!.Select(t => t.Id));
        var rules = CombatProfileMapping.ToRules(v, "player");
        Assert.Empty(rules.AlwaysOn);
        // Hooks (SPRINT_H2_1 T5): Ambusher's +2 / +2 from hiding, Slippery's 1-AP Disengage.
        Assert.Equal((2, 2), (rules.AmbushAccuracyBonus, rules.AmbushDamageBonus));
        Assert.Equal(1, RulesConfig.Default.ApCost(ActionType.Disengage, rules));
        Assert.Equal(["disengage:1"], v.ApCosts!.Select(c => $"{c.Type}:{c.Ap}"));
    }

    [Fact]
    public void Mystic10_Golden()
    {
        var v = Build("mystic", 10, new()
        {
            [2] = "entangle", [4] = "mend_2", [6] = "affinity:warden", [8] = "trait:lifeline", [10] = "miracle",
        });

        // HP 16 + 3 × 9; melee +1 at 3, 6, 9; +1 AP at 5; +1 dodge at 8, Lifeline's stand-in +1 dodge.
        Assert.Equal("43 5 10 3/0 13 d4 5 8/1 resist 0", Row(v));
        Assert.Equal(["mend_2", "haste", "entangle", "ward", "mass_mend", "miracle"], v.Abilities!.Select(a => a.Id));
        Assert.Equal(["field_medic", "lifeline"], v.Traits!.Select(t => t.Id));
        Assert.Equal(1, RulesConfig.Default.ApCost(ActionType.Stabilize, CombatProfileMapping.ToRules(v, "player"))); // Field Medic
        Assert.Equal(["mender", "warden"], v.LeyAffinities!.Select(a => a.Id));
    }

    [Fact]
    public void Arcanist10_Golden()
    {
        var v = Build("arcanist", 10, new()
        {
            [2] = "stoneskin", [4] = "trait:focus", [6] = "arc", [8] = "hex_2", [10] = "arc_2",
        });

        // HP 12 + 2 × 9; ranged +1 at 3, 6, 9 and Focus +1; +1 AP at 5; +1 dodge at 8.
        Assert.Equal("30 5 10 -1/5 12 d4 5 8/0 resist 0", Row(v));
        Assert.Equal(["firebolt", "sap", "stoneskin", "ley_burst", "arc_2", "hex_2"], v.Abilities!.Select(a => a.Id));
        Assert.Equal(["ley_touched", "focus"], v.Traits!.Select(t => t.Id));
        Assert.Equal(1, v.ChannelingPowerBonus); // Ley-Touched
        Assert.Equal(1, CombatProfileMapping.ToRules(v, "player").ChannelingPowerBonus);
    }

    [Fact]
    public void EveryClass_BuildsAtEveryLevel_WithEveryOption()
    {
        // Every option of every level builds (an upgrade with its base on the default path), so no class file can ship a
        // choice a character can't take.
        foreach (var c in Classes.All)
            for (int level = 2; level <= ClassCatalog.MaxLevel; level++)
                foreach (var option in c.Level(level).Choice)
                {
                    var choices = new Dictionary<int, string> { [level] = option };
                    // An upgrade of an ability offered by an earlier choice needs that choice too.
                    for (int earlier = 2; earlier < level; earlier++)
                        if (Classes.Abilities.BaseOf(option) is { } b && c.Level(earlier).Choice.Contains(b)) choices[earlier] = b;
                    var v = Build(c.Id, ClassCatalog.MaxLevel, choices);
                    Assert.Equal($"{c.Name} {ClassCatalog.MaxLevel}", v.ProfileName);
                }
    }

    // ----- Upgrades, defaults, bad choices -----

    [Fact]
    public void Upgrade_TakesItsBasesSlot_SoTheBarDoesntReshuffle()
    {
        var before = Build("ranger", 3, new() { [2] = "dash" }).Abilities!.Select(a => a.Id).ToList();
        var after = Build("ranger", 4, new() { [2] = "dash", [4] = "twin_shot_2" }).Abilities!.Select(a => a.Id).ToList();
        Assert.Equal(["twin_shot", "mark", "dash", "overwatch"], before);
        Assert.Equal(["twin_shot_2", "mark", "dash", "overwatch"], after);
    }

    [Fact]
    public void MissingChoices_TakeTheFirstOption()
    {
        var v = Build("ranger", 4);
        Assert.Equal(["twin_shot_2", "mark", "dash", "overwatch"], v.Abilities!.Select(a => a.Id));
    }

    [Fact]
    public void AbilitiesAreFreshCopies()
    {
        var a = Build("ranger", 1);
        var b = Build("ranger", 1);
        Assert.NotSame(a.Abilities![0], b.Abilities![0]);
        Assert.NotSame(a.Traits![0], b.Traits![0]);
    }

    [Theory]
    [InlineData(2, 2, "hide", "level 2 doesn't offer 'hide' (it offers dash, entangle, pinning_shot)")]
    [InlineData(3, 4, "mark_2", "a choice for level 4 ('mark_2'), above the character's level")]
    [InlineData(3, 3, "dash", "level 3 has no choice")]
    [InlineData(3, 1, "dash", "level 1 has no choice")]
    public void BadChoice_IsRejected_NamingTheLevel(int level, int choiceLevel, string option, string expected)
    {
        var ex = Assert.Throws<CharacterBuildException>(() => Build("ranger", level, new() { [choiceLevel] = option }));
        Assert.Contains($"Ranger {level}", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Theory]
    [InlineData("paladin", 1, 0, "Unknown class 'paladin'")]
    [InlineData("ranger", 0, 0, "level must be between 1 and 10")]
    [InlineData("ranger", 11, 0, "level must be between 1 and 10")]
    [InlineData("ranger", 1, 4, "Injuries must be between 0 and 3")]
    [InlineData("ranger", 1, -1, "Injuries must be between 0 and 3")]
    public void BadInput_IsRejected(string id, int level, int injuries, string expected)
    {
        Assert.Contains(expected, Assert.Throws<CharacterBuildException>(() => Build(id, level, injuries: injuries)).Message);
    }

    [Fact]
    public void UpgradeWithoutItsBase_IsRejected()
    {
        // A class offering Mark at 2 and Mark II at 6: taking Mark II without Mark is a bad choice.
        var dir = Directory.CreateTempSubdirectory("build-").FullName;
        try
        {
            var path = Path.Combine(dir, "classes.json");
            File.WriteAllText(path, """
                { "classes": [ { "id": "tester", "name": "Tester", "role": "r", "primaryAccuracy": "ranged",
                  "base": { "hp": 10, "move": 5, "speed": 10, "meleeAccuracy": 0, "rangedAccuracy": 0, "dodge": 10, "damage": "d6", "ap": 4 },
                  "abilities": ["dash"], "leyAffinities": ["marksman"],
                  "levels": { "2": { "choice": ["hide", "mark"] }, "3": { "gain": { "rangedAccuracy": 1 } }, "4": {}, "5": {},
                              "6": { "gain": { "rangedAccuracy": 1 }, "choice": ["mark_2", "haste"] }, "7": {}, "8": {},
                              "9": { "gain": { "rangedAccuracy": 1 } }, "10": {} } } ] }
                """);
            var classes = ClassCatalog.FromFile(path, Classes.Abilities, Classes.Affinities, Classes.Traits);
            var ex = Assert.Throws<CharacterBuildException>(() =>
                CharacterBuild.Build(BuildInput.Of("tester", 6, new Dictionary<int, string> { [2] = "hide", [6] = "mark_2" }), classes));
            Assert.Contains("level 6: 'mark_2' upgrades 'mark', which this character doesn't have", ex.Message);

            // Taking Mark first, it replaces it.
            var v = CharacterBuild.Build(BuildInput.Of("tester", 6, new Dictionary<int, string> { [2] = "mark", [6] = "mark_2" }), classes);
            Assert.Equal(["dash", "mark_2"], v.Abilities!.Select(a => a.Id));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ----- Injuries (CP14) -----

    [Theory]
    [InlineData(0, 24)]
    [InlineData(1, 22)] // −10% of 24, rounded down: 2
    [InlineData(2, 20)]
    [InlineData(3, 18)]
    public void Injuries_TakeTenPercentOfTheUninjuredMaxHpEach(int injuries, int maxHp)
    {
        Assert.Equal(maxHp, Build("vanguard", 1, injuries: injuries).MaxHp);
    }

    [Theory]
    [InlineData(5, 1)]  // at least 1
    [InlineData(9, 1)]
    [InlineData(14, 1)]
    [InlineData(24, 2)]
    [InlineData(87, 8)]
    public void InjuryHp_IsTenPercentRoundedDown_AtLeastOne(int maxHp, int perInjury)
    {
        Assert.Equal(perInjury, CharacterBuild.InjuryHp(maxHp));
    }

    [Fact]
    public void Injuries_ComeLast_AfterTraitsAndLevels()
    {
        // Vanguard 4 with Unyielding: 24 + 12 + 9 = 45 uninjured; one injury takes 4.
        Assert.Equal(45, Build("vanguard", 4, new() { [4] = "trait:unyielding" }).MaxHp);
        Assert.Equal(41, Build("vanguard", 4, new() { [4] = "trait:unyielding" }, injuries: 1).MaxHp);
    }

    // ----- Every shipped class builds at every level with every option -----

    [Fact]
    public void EveryShippedClass_BuildsAtEveryLevel_WithEveryOption()
    {
        foreach (var c in Classes.All)
            for (int level = 1; level <= ClassCatalog.MaxLevel; level++)
            {
                Build(c.Id, level);
                for (int l = 2; l <= level; l++)
                    foreach (var option in c.Level(l).Choice)
                    {
                        var v = Build(c.Id, level, new() { [l] = option });
                        Assert.InRange(v.MaxAp ?? 0, CombatProfileCatalog.MinAp, CombatProfileCatalog.MaxApLimit);
                        Assert.InRange(v.VisionRange ?? 0, CombatProfileCatalog.MinVision, RpgGame.Rules.RulesConfig.MaxVisionRange);
                    }
            }
    }

    [Fact]
    public void Hooks_FromSeveralTraits_TakeTheLowestCost_AndAddBonuses()
    {
        // Level-1 hooks alone: none of the four signature classes sets a value it doesn't own.
        Assert.Null(Build("vanguard", 1).ApCosts);
        Assert.Equal(["stabilize:1"], Build("mystic", 1).ApCosts!.Select(c => $"{c.Type}:{c.Ap}"));
        Assert.Equal((2, 2, null), (Build("rogue", 1).AmbushAccuracyBonus, Build("rogue", 1).AmbushDamageBonus, Build("rogue", 1).ChannelingPowerBonus));
        Assert.Equal(1, Build("arcanist", 1).ChannelingPowerBonus);
        Assert.Null(Build("arcanist", 1).AmbushAccuracyBonus);
    }

    // ----- Stamina values (SPRINT_STAMINA_PROTOTYPE T2, P2) -----

    [Fact]
    public void Stamina_IsTheClasss_AndDodgeGainsRaiseDefenceToo()
    {
        var level1 = Build("vanguard", 1).Stamina!;
        Assert.Equal((12, 15, "block", 3, true, 1), (level1.Max, level1.Defence, level1.Kind, level1.BlockValue, level1.BlocksRanged, level1.Poise));

        // +1 Dodge at level 8; the maximum doesn't grow.
        var level10 = Build("vanguard", 10);
        Assert.Equal((11, 16, 12), (level10.Dodge, level10.Stamina!.Defence, level10.Stamina.Max));
        Assert.Equal(15, Classes.Find("vanguard")!.Stamina!.Defence); // the class file's own values aren't touched
    }

    [Fact]
    public void EveryClassAndProfile_HasStaminaValues()
    {
        Assert.All(Classes.All, c => Assert.NotNull(c.Stamina));
        Assert.All(TestProfiles.Catalog.All, p => Assert.NotNull(p.Snapshot().Stamina));
    }

    [Theory]
    [InlineData("shield_bash", 3)]
    [InlineData("garrote", 3)]
    public void StunningBlows_TradeTheStunForImpact(string id, int ap)
    {
        var ability = AbilityMapping.ToRules(TestProfiles.Catalog.Abilities.Find(id)!);
        Assert.Equal(ap, ability.ApCost);
        Assert.Equal(5, ability.Stamina!.Impact);
        Assert.True(ability.Stamina.Skips("stunned"));
    }
}
