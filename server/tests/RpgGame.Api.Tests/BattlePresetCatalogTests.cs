using RpgGame.Api.CombatProfiles;
using RpgGame.Api.Maps;
using RpgGame.Api.QuickBattle;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

public class BattlePresetCatalogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("presets-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Write(string file, string json) => File.WriteAllText(Path.Combine(_dir, file), json);

    private const string Valid = """
        { "id": "duel", "name": "Duel", "combatants": [
            { "name": "Hero",   "side": "party", "profile": "scout", "hp": 10, "damage": "d6", "at": [0, 0] },
            { "name": "Goblin", "side": "enemy", "profile": "grunt", "at": [0, 1] } ] }
        """;

    [Fact]
    public void ShippedPresets_AllLoad_AndIncludeTheE2EPreset()
    {
        var catalog = BattlePresetCatalog.FromAppDirectory(TestProfiles.Catalog);
        Assert.Contains(catalog.All, p => p.Id == "skirmish");
        Assert.Contains(catalog.All, p => p.Id == "training-dummy");
        Assert.Contains(catalog.All, p => p.Id == "rescue");
        Assert.Contains(catalog.All, p => p.Id == "reactions");
        Assert.Contains(catalog.All, p => p.Id == "open-field");
        string[] fogged = ["fog", "ambush", "lurkers", "class-rogue"]; // 3C PR 1, PR 4; H2.1 PR 2
        Assert.All(fogged, id => Assert.True(catalog.Find(id)!.FogOfWar));
        Assert.All(catalog.All.Where(p => !fogged.Contains(p.Id)), p => Assert.False(p.FogOfWar)); // the rest stay unfogged (V5)
        Assert.Contains(catalog.All, p => p.Id == "farmstead");
        Assert.Contains(catalog.All, p => p.Id == "ruins");
        Assert.Contains(catalog.All, p => p.Id == "ley-points");
        Assert.Contains(catalog.All, p => p.Id == "marsh");
        Assert.Equal("skirmish", catalog.All[0].Id); // default in the menu
    }

    // ----- Class combatants (H2.1, SPRINT_H2_1 K5) -----

    [Fact]
    public void ClassCombatant_IsBuiltFromItsClassLevelAndChoices()
    {
        Write("p.json", """
            { "id": "p", "name": "P", "combatants": [
                { "name": "Kestrel", "side": "party", "class": "ranger", "level": 4, "choices": { "2": "pinning_shot", "4": "trait:steady_aim" }, "at": [0, 0] },
                { "name": "Goblin", "side": "enemy", "profile": "grunt", "at": [0, 1] } ] }
            """);
        var kestrel = Assert.Single(new BattlePresetCatalog(_dir, TestProfiles.Catalog).All).Combatants[0];
        Assert.Equal(("ranger", "Ranger 4"), (kestrel.Profile.ProfileId, kestrel.Profile.ProfileName));
        Assert.Equal(["twin_shot", "mark", "pinning_shot", "overwatch"], kestrel.Profile.Abilities!.Select(a => a.Id));
        Assert.Equal(2 + 1 + 1, kestrel.Profile.RangedAccuracy); // base, level 3, Steady Aim
        Assert.Equal(["keen_eyes", "steady_aim"], kestrel.Profile.Traits!.Select(t => t.Id));
    }

    [Fact]
    public void ClassCombatant_DefaultsToLevel1()
    {
        Write("p.json", """
            { "id": "p", "name": "P", "combatants": [
                { "name": "Bram", "side": "party", "class": "vanguard", "at": [0, 0] },
                { "name": "Goblin", "side": "enemy", "profile": "grunt", "at": [0, 1] } ] }
            """);
        var bram = Assert.Single(new BattlePresetCatalog(_dir, TestProfiles.Catalog).All).Combatants[0];
        Assert.Equal(("Vanguard 1", 24), (bram.Profile.ProfileName, bram.Profile.MaxHp));
    }

    [Fact]
    public void ClassCombatant_OverridesApplyAfterTheBuild()
    {
        Write("p.json", """
            { "id": "p", "name": "P", "combatants": [
                { "name": "Bram", "side": "party", "class": "vanguard", "level": 3, "hp": 5, "dodge": 2, "abilities": ["dash"], "startHp": 4, "at": [0, 0] },
                { "name": "Goblin", "side": "enemy", "profile": "grunt", "at": [0, 1] } ] }
            """);
        var bram = Assert.Single(new BattlePresetCatalog(_dir, TestProfiles.Catalog).All).Combatants[0];
        Assert.Equal((5, 2, 2), (bram.Profile.MaxHp, bram.Profile.Dodge, bram.Profile.MeleeAccuracy)); // melee: base 1 + level 3
        Assert.Equal(["dash"], bram.Profile.Abilities!.Select(a => a.Id));
        Assert.Equal(4, bram.StartHp);
        Assert.Equal("Vanguard 3", bram.Profile.ProfileName);
    }

    [Theory]
    [InlineData("\"profile\": \"scout\", \"class\": \"ranger\"", "Hero: give 'profile' or 'class', not both or neither")]
    [InlineData("\"hp\": 3", "Hero: give 'profile' or 'class', not both or neither")]
    [InlineData("\"class\": \"paladin\"", "Hero: 'class' must name a class (got 'paladin')")]
    [InlineData("\"class\": \"ranger\", \"level\": 12", "Hero: Ranger: level must be between 1 and 10")]
    [InlineData("\"class\": \"ranger\", \"level\": 2, \"choices\": { \"2\": \"hide\" }", "Hero: Ranger 2: level 2 doesn't offer 'hide'")]
    [InlineData("\"class\": \"ranger\", \"choices\": { \"two\": \"dash\" }", "'choices': 'two' isn't a level")]
    [InlineData("\"profile\": \"scout\", \"level\": 2", "'level' and 'choices' need a 'class'")]
    public void BrokenClassCombatant_FailsWithTheFileAndCombatant(string who, string expected)
    {
        Write("p.json", $$"""
            { "id": "p", "name": "P", "combatants": [
                { "name": "Hero", "side": "party", {{who}}, "at": [0, 0] },
                { "name": "Goblin", "side": "enemy", "profile": "grunt", "at": [0, 1] } ] }
            """);
        var ex = Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(_dir, TestProfiles.Catalog));
        Assert.Contains("p.json", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void ClassMonster_IsRefused()
    {
        Write("p.json", """
            { "id": "p", "name": "P", "combatants": [
                { "name": "Hero", "side": "party", "profile": "scout", "at": [0, 0] },
                { "name": "Rival", "side": "enemy", "class": "ranger", "at": [0, 1] } ] }
            """);
        Assert.Contains("Rival: 'class' is for party combatants (monsters keep profiles)",
            Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(_dir, TestProfiles.Catalog)).Message);
    }

    [Fact]
    public void ShippedClassPresets_BuildTheirClasses()
    {
        var all = BattlePresetCatalog.FromAppDirectory(TestProfiles.Catalog).All;
        // One preset per class (SPRINT_H2_1 K6), led by that class at level 1.
        foreach (var id in new[] { "vanguard", "ranger", "reaver", "rogue", "mystic", "arcanist" })
        {
            var lead = all.Single(p => p.Id == $"class-{id}").Combatants.First(c => c.Side == "party");
            Assert.Equal((id, 1), (lead.Profile.ProfileId, int.Parse(lead.Profile.ProfileName!.Split(' ')[1])));
        }
        // The Rogue starts Hidden.
        var rogue = all.Single(p => p.Id == "class-rogue");
        Assert.True(rogue.Combatants.First().Hidden);
        var veterans = all.Single(p => p.Id == "veterans");
        var party = veterans.Combatants.Where(c => c.Side == "party").ToList();
        Assert.Equal(["Vanguard 7", "Ranger 7"], party.Select(c => c.Profile.ProfileName));
        Assert.Contains("bulwark", party[0].Profile.Abilities!.Select(a => a.Id));
        Assert.Contains("volley", party[1].Profile.Abilities!.Select(a => a.Id));
    }

    // ----- Maps (3M.2) -----

    private MapCatalog Maps()
    {
        var dir = Directory.CreateDirectory(Path.Combine(_dir, "maps")).FullName;
        File.WriteAllText(Path.Combine(dir, "yard.json"), """
            { "id": "yard", "name": "Yard", "terrain": ["......", "..##..", "......", "......", "......"] }
            """);
        return new MapCatalog(dir);
    }

    [Fact]
    public void PresetOnAMap_TakesItsSizeAndTerrain()
    {
        Write("p.json", """
            { "id": "p", "name": "P", "map": "yard", "combatants": [
                { "name": "Hero", "side": "party", "profile": "scout", "at": [0, 0] },
                { "name": "Goblin", "side": "enemy", "profile": "grunt", "at": [5, 4] } ] }
            """);
        var preset = Assert.Single(new BattlePresetCatalog(_dir, TestProfiles.Catalog, Maps()).All);
        Assert.Equal(("yard", "Yard", 6, 5), (preset.MapId, preset.MapName, preset.GridWidth, preset.GridHeight));
        Assert.Equal("..##..", preset.Terrain![1]);
    }

    [Theory]
    [InlineData("\"map\": \"nowhere\",", "[0, 0]", "'map' must name a map file")]
    [InlineData("\"map\": \"yard\", \"grid\": [6, 5],", "[0, 0]", "give 'map' or 'grid', not both")]
    [InlineData("\"map\": \"yard\",", "[2, 1]", "'at' [2, 1] can't be stood on (Wall)")]
    [InlineData("\"map\": \"yard\",", "[6, 0]", "outside the grid")]
    public void PresetOnAMap_Broken_Fails(string mapField, string heroAt, string expected)
    {
        Write("p.json", $$"""
            { "id": "p", "name": "P", {{mapField}} "combatants": [
                { "name": "Hero", "side": "party", "profile": "scout", "at": {{heroAt}} },
                { "name": "Goblin", "side": "enemy", "profile": "grunt", "at": [5, 4] } ] }
            """);
        var ex = Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(_dir, TestProfiles.Catalog, Maps()));
        Assert.Contains("p.json", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void ShippedPresets_EveryPartyMemberCanReachAnEnemy()
    {
        // SPRINT_3M M5: a warning in the test suite rather than a startup failure.
        foreach (var preset in BattlePresetCatalog.FromAppDirectory(TestProfiles.Catalog).All)
        {
            var map = preset.Terrain is { } rows ? BattleMap.Parse(rows) : BattleMap.Open(preset.GridWidth, preset.GridHeight);
            var enemies = preset.Combatants.Where(c => c.Side == BattlePresetCatalog.Enemy).Select(c => new GridPosition(c.X, c.Y)).ToList();
            foreach (var hero in preset.Combatants.Where(c => c.Side == BattlePresetCatalog.Party))
                Assert.True(enemies.Any(e => Pathfinder.Path(map, new GridPosition(hero.X, hero.Y), e) is not null),
                    $"{preset.Id}: {hero.Name} can't reach any enemy");
        }
    }

    [Fact]
    public void ValidPreset_Loads_EnemiesDefaultToAi()
    {
        Write("duel.json", Valid);
        var preset = Assert.Single(new BattlePresetCatalog(_dir, TestProfiles.Catalog).All);
        Assert.False(preset.Combatants.Single(c => c.Name == "Hero").IsAiControlled);
        Assert.True(preset.Combatants.Single(c => c.Name == "Goblin").IsAiControlled);
    }

    [Fact]
    public void Profile_IsCopied_AndOverridesWin()
    {
        Write("duel.json", Valid);
        var preset = Assert.Single(new BattlePresetCatalog(_dir, TestProfiles.Catalog).All);

        // Goblin: the grunt profile unchanged.
        var goblin = preset.Combatants.Single(c => c.Name == "Goblin").Profile;
        var grunt = TestProfiles.Catalog.Find("grunt")!;
        Assert.Equal(("grunt", "Grunt", grunt.MaxHp, grunt.MovementRange, grunt.Dodge, grunt.BaseDamage),
            (goblin.ProfileId, goblin.ProfileName, goblin.MaxHp, goblin.MovementRange, goblin.Dodge, goblin.BaseDamage));

        // Hero: the scout profile with hp and damage overridden; everything else from the scout.
        var hero = preset.Combatants.Single(c => c.Name == "Hero").Profile;
        var scout = TestProfiles.Catalog.Find("scout")!;
        Assert.Equal(("scout", 10, "d6", scout.MovementRange, scout.Speed, scout.RangedAccuracy),
            (hero.ProfileId, hero.MaxHp, hero.BaseDamage, hero.MovementRange, hero.Speed, hero.RangedAccuracy));
    }

    [Fact]
    public void AllOverrideFields_Apply()
    {
        Write("o.json", """
            { "id": "o", "name": "O", "combatants": [
                { "name": "A", "side": "party", "profile": "bruiser", "hp": 3, "damage": "d12", "speed": 1,
                  "move": 2, "meleeAccuracy": 5, "rangedAccuracy": -4, "dodge": 17, "ap": 7, "conditionResist": 40, "at": [0, 0] },
                { "name": "B", "side": "enemy", "profile": "grunt", "at": [0, 1] } ] }
            """);
        var a = new BattlePresetCatalog(_dir, TestProfiles.Catalog).All[0].Combatants[0].Profile;
        Assert.Equal((3, "d12", 1, 2, 5, -4, 17, (int?)7, (int?)40),
            (a.MaxHp, a.BaseDamage, a.Speed, a.MovementRange, a.MeleeAccuracy, a.RangedAccuracy, a.Dodge, a.MaxAp, a.ConditionResist));
    }

    [Fact]
    public void Fog_And_Vision_Apply()
    {
        // 3C PR 1: "fog" opts a preset into fog of war (default off); "vision" overrides a combatant's vision range.
        Write("f.json", """
            { "id": "f", "name": "F", "fog": true, "combatants": [
                { "name": "A", "side": "party", "profile": "bruiser", "vision": 12, "at": [0, 0] },
                { "name": "B", "side": "enemy", "profile": "grunt", "at": [0, 1] } ] }
            """);
        var preset = new BattlePresetCatalog(_dir, TestProfiles.Catalog).All[0];
        Assert.True(preset.FogOfWar);
        Assert.Equal(12, preset.Combatants[0].Profile.VisionRange);
        Assert.Equal(7, preset.Combatants[1].Profile.VisionRange); // the grunt's own
    }

    [Fact]
    public void Perception_And_Hidden_Apply_AndHiddenNeedsFog()
    {
        // 3C PR 4, SPRINT_3C H2/H3: "perception" overrides the spotting bonus (0–10, 0 stored as null); "hidden" starts a
        // combatant Hidden, which only means something in a fogged battle.
        Write("h.json", """
            { "id": "h", "name": "H", "fog": true, "combatants": [
                { "name": "A", "side": "party", "profile": "bruiser", "perception": 4, "at": [0, 0] },
                { "name": "B", "side": "enemy", "profile": "scout", "perception": 0, "hidden": true, "at": [0, 4] } ] }
            """);
        var preset = new BattlePresetCatalog(_dir, TestProfiles.Catalog).All[0];
        Assert.Equal((4, false), (preset.Combatants[0].Profile.Perception, preset.Combatants[0].Hidden));
        Assert.Equal(((int?)null, true), (preset.Combatants[1].Profile.Perception, preset.Combatants[1].Hidden));

        Write("h.json", Valid.Replace("\"at\": [0, 1]", "\"hidden\": true, \"at\": [0, 1]"));
        Assert.Contains("'hidden' needs 'fog': true", Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(_dir, TestProfiles.Catalog)).Message);
        File.Delete(Path.Combine(_dir, "h.json"));

        Write("p.json", Valid.Replace("\"damage\": \"d6\",", "\"damage\": \"d6\", \"perception\": 11,"));
        Assert.Contains("'perception' must be between 0 and 10", Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(_dir, TestProfiles.Catalog)).Message);
    }

    [Fact]
    public void Fog_DefaultsToOff()
    {
        Write("duel.json", Valid);
        Assert.False(new BattlePresetCatalog(_dir, TestProfiles.Catalog).All[0].FogOfWar);
    }

    [Fact]
    public void Intel_DefaultsToShared_AndCalloutNeedsFog()
    {
        // 3C PR 3, SPRINT_3C S1: "intel" is "shared" (default) or "callout", which only makes sense with fog.
        Write("duel.json", Valid);
        Assert.Equal("shared", new BattlePresetCatalog(_dir, TestProfiles.Catalog).All[0].IntelSharing);

        Write("duel.json", Valid.Replace("\"name\": \"Duel\",", "\"name\": \"Duel\", \"fog\": true, \"intel\": \"callout\","));
        Assert.Equal("callout", new BattlePresetCatalog(_dir, TestProfiles.Catalog).All[0].IntelSharing);

        Write("duel.json", Valid.Replace("\"name\": \"Duel\",", "\"name\": \"Duel\", \"intel\": \"callout\","));
        Assert.Contains("needs 'fog': true", Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(_dir, TestProfiles.Catalog)).Message);

        Write("duel.json", Valid.Replace("\"name\": \"Duel\",", "\"name\": \"Duel\", \"fog\": true, \"intel\": \"radio\","));
        Assert.Contains("'intel' must be", Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(_dir, TestProfiles.Catalog)).Message);
    }

    [Fact]
    public void LeyAffinities_Override_ReplacesTheProfiles()
    {
        // 3M.5: a preset can give a combatant other ley affinities, or none with an empty list.
        Write("la.json", """
            { "id": "la", "name": "LA", "combatants": [
                { "name": "Hero",  "side": "party", "profile": "skirmisher", "leyAffinities": ["mender", "strider"], "at": [0, 0] },
                { "name": "Plain", "side": "party", "profile": "bruiser", "leyAffinities": [], "at": [1, 0] },
                { "name": "Brute", "side": "enemy", "profile": "brute", "at": [0, 1] } ] }
            """);
        var combatants = new BattlePresetCatalog(_dir, TestProfiles.Catalog).All[0].Combatants;
        Assert.Equal(["mender", "strider"], combatants[0].Profile.LeyAffinities!.Select(a => a.Id));
        Assert.Null(combatants[1].Profile.LeyAffinities);
        Assert.Equal(["ravager"], combatants[2].Profile.LeyAffinities!.Select(a => a.Id)); // the profile's own
    }

    [Fact]
    public void LeyAffinities_Override_RejectsUnknownIds()
    {
        Write("la.json", """
            { "id": "la", "name": "LA", "combatants": [
                { "name": "Hero", "side": "party", "profile": "scout", "leyAffinities": ["brawler"], "at": [0, 0] },
                { "name": "Goblin", "side": "enemy", "profile": "grunt", "at": [0, 1] } ] }
            """);
        var ex = Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(_dir, TestProfiles.Catalog));
        Assert.Contains("'leyAffinities'", ex.Message);
        Assert.Contains("brawler", ex.Message);
    }

    [Theory]
    [InlineData("ambush", new[] { "Goblin Archer", "Goblin Bowman", "Ogre" })]
    [InlineData("lurkers", new[] { "Scout" })]
    public void ShippedHidingPresets_StartTheirLurkersOutOfTheOtherSidesSight(string id, string[] hidden)
    {
        // 3C PR 4: on the Woods map, behind the hedges. Seen at the start, they'd face spot rolls at the end of tick 1.
        var preset = BattlePresetCatalog.FromAppDirectory(TestProfiles.Catalog).All.Single(p => p.Id == id);
        Assert.Equal("woods", preset.MapId);
        Assert.Equal(hidden, preset.Combatants.Where(c => c.Hidden).Select(c => c.Name));
        var map = BattleMap.Parse(preset.Terrain!);
        foreach (var lurker in preset.Combatants.Where(c => c.Hidden))
            foreach (var other in preset.Combatants.Where(c => c.Side != lurker.Side))
                Assert.False(Vision.Sees(map, new GridPosition(other.X, other.Y), CombatProfileMapping.VisionRange(other.Profile),
                    new GridPosition(lurker.X, lurker.Y)), $"{other.Name} sees {lurker.Name}");
    }

    [Fact]
    public void ShippedLeyPoints_IsOnTheWellspring_WithItsLeyPoints()
    {
        var preset = BattlePresetCatalog.FromAppDirectory(TestProfiles.Catalog).All.Single(p => p.Id == "ley-points");
        Assert.Equal("wellspring", preset.MapId);
        Assert.Equal(["heart", "forge", "grove", "stream", "barrow"], preset.LeyPoints.Select(l => l.Id));
        var skirmisher = preset.Combatants.Single(c => c.Name == "Skirmisher");
        Assert.Equal(["mender", "strider"], skirmisher.Profile.LeyAffinities!.Select(a => a.Id));
        Assert.Contains(skirmisher.Profile.Abilities!, a => a.Id == "ley_burst");
    }

    [Fact]
    public void OpportunityAttacks_Override_IsStoredOnlyWhenFalse()
    {
        // 3B.6: unset (or true) leaves the stored value null, which reads as "makes opportunity attacks".
        Write("oa.json", """
            { "id": "oa", "name": "OA", "combatants": [
                { "name": "Hero",  "side": "party", "profile": "scout", "at": [0, 0] },
                { "name": "Dummy", "side": "enemy", "profile": "grunt", "opportunityAttacks": false, "at": [0, 1] },
                { "name": "Mook",  "side": "enemy", "profile": "grunt", "opportunityAttacks": true, "at": [0, 2] } ] }
            """);
        var combatants = new BattlePresetCatalog(_dir, TestProfiles.Catalog).All[0].Combatants;
        Assert.Equal([null, false, null], combatants.Select(c => c.Profile.OpportunityAttacks));
        Assert.Equal([true, false, true], combatants.Select(c => CombatProfileMapping.ToRules(c.Profile).OpportunityAttacks));
    }

    [Fact]
    public void ShippedReactions_PutsEachHeroNextToExactlyOneEnemy()
    {
        // The first round is the choice between stepping away (an opportunity attack) and Disengaging.
        var preset = BattlePresetCatalog.FromAppDirectory(TestProfiles.Catalog).All.Single(p => p.Id == "reactions");
        var enemies = preset.Combatants.Where(c => c.Side == "enemy").ToList();
        foreach (var hero in preset.Combatants.Where(c => c.Side == "party"))
            Assert.Single(enemies, e => Math.Max(Math.Abs(e.X - hero.X), Math.Abs(e.Y - hero.Y)) == 1);
    }

    [Fact]
    public void ShippedTrainingDummy_MakesNoOpportunityAttacks()
    {
        var dummy = BattlePresetCatalog.FromAppDirectory(TestProfiles.Catalog).All
            .Single(p => p.Id == "training-dummy").Combatants.Single(c => c.Name == "Dummy");
        Assert.False(CombatProfileMapping.ToRules(dummy.Profile).OpportunityAttacks);
    }

    [Fact]
    public void Downs_OverridesTheSideDefault()
    {
        // 3B.5: unset means by side (party goes down, enemies die); "downs" overrides per combatant.
        Write("d.json", """
            { "id": "d", "name": "D", "combatants": [
                { "name": "Hero", "side": "party", "profile": "scout", "at": [0, 0] },
                { "name": "Boss", "side": "enemy", "profile": "brute", "downs": true, "at": [0, 1] },
                { "name": "Mook", "side": "enemy", "profile": "grunt", "at": [0, 2] } ] }
            """);
        var combatants = new BattlePresetCatalog(_dir, TestProfiles.Catalog).All[0].Combatants;
        Assert.Equal([null, true, null], combatants.Select(c => c.Profile.CanBeDowned));
        Assert.True(CombatProfileMapping.CanBeDowned(combatants[0].Profile, "player"));
        Assert.True(CombatProfileMapping.CanBeDowned(combatants[1].Profile, "monster"));
        Assert.False(CombatProfileMapping.CanBeDowned(combatants[2].Profile, "monster"));
    }

    [Theory]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "party", "profile": "scout", "at": [0, 0] } ] }""", "at least one enemy")]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "party", "profile": "wizard", "at": [0, 0] }, { "name": "B", "side": "enemy", "profile": "grunt", "at": [1, 0] } ] }""", "'profile'")]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "party", "at": [0, 0] }, { "name": "B", "side": "enemy", "profile": "grunt", "at": [1, 0] } ] }""", "'profile'")]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "party", "profile": "scout", "hp": 0, "at": [0, 0] }, { "name": "B", "side": "enemy", "profile": "grunt", "at": [1, 0] } ] }""", "'hp'")]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "party", "profile": "scout", "move": 0, "at": [0, 0] }, { "name": "B", "side": "enemy", "profile": "grunt", "at": [1, 0] } ] }""", "'move'")]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "party", "profile": "scout", "hp": 5, "damage": "d6", "at": [0, 0] }, { "name": "B", "side": "enemy", "profile": "grunt", "hp": 5, "damage": "d6", "at": [0, 0] } ] }""", "already taken")]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "party", "profile": "scout", "hp": 5, "damage": "d6", "at": [0, 20] }, { "name": "B", "side": "enemy", "profile": "grunt", "hp": 5, "damage": "d6", "at": [1, 0] } ] }""", "outside the grid")]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "party", "profile": "scout", "hp": 5, "damage": "2d6", "at": [0, 0] }, { "name": "B", "side": "enemy", "profile": "grunt", "hp": 5, "damage": "d6", "at": [1, 0] } ] }""", "'damage'")]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "ally", "hp": 5, "damage": "d6", "at": [0, 0] } ] }""", "'side'")]
    [InlineData("""{ "name": "X", "combatants": [] }""", "'id'")]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "party", "profile": "scout", "ap": 0, "at": [0, 0] }, { "name": "B", "side": "enemy", "profile": "grunt", "at": [1, 0] } ] }""", "'ap'")]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "party", "profile": "scout", "conditionResist": 150, "at": [0, 0] }, { "name": "B", "side": "enemy", "profile": "grunt", "at": [1, 0] } ] }""", "'conditionResist'")]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "party", "profile": "scout", "vision": 0, "at": [0, 0] }, { "name": "B", "side": "enemy", "profile": "grunt", "at": [1, 0] } ] }""", "'vision'")]
    [InlineData("""{ "id": "x", "name": "X", "combatants": [ { "name": "A", "side": "party", "profile": "scout", "vision": 21, "at": [0, 0] }, { "name": "B", "side": "enemy", "profile": "grunt", "at": [1, 0] } ] }""", "'vision'")]
    [InlineData("""{ not json""", "invalid JSON")]
    public void BrokenPreset_FailsWithTheFileName(string json, string expected)
    {
        Write("broken.json", json);
        var ex = Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(_dir, TestProfiles.Catalog));
        Assert.Contains("broken.json", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Theory]
    [InlineData(4, 20)]
    [InlineData(20, 4)]
    [InlineData(61, 20)]
    [InlineData(20, 61)]
    public void GridOutsideTheSizeLimits_IsRejected(int width, int height)
    {
        // SPRINT_3M M1: maps are 5×5 to 60×60.
        Write("big.json", $$"""
            { "id": "x", "name": "X", "grid": [{{width}}, {{height}}], "combatants": [
                { "name": "A", "side": "party", "profile": "scout", "at": [0, 0] },
                { "name": "B", "side": "enemy", "profile": "grunt", "at": [1, 0] } ] }
            """);
        var ex = Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(_dir, TestProfiles.Catalog));
        Assert.Contains("'grid' must be between 5 and 60 on each side", ex.Message);
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(60, 60)]
    [InlineData(40, 24)]
    public void GridWithinTheSizeLimits_Loads(int width, int height)
    {
        Write("ok.json", $$"""
            { "id": "x", "name": "X", "grid": [{{width}}, {{height}}], "combatants": [
                { "name": "A", "side": "party", "profile": "scout", "at": [0, 0] },
                { "name": "B", "side": "enemy", "profile": "grunt", "at": [{{width - 1}}, {{height - 1}}] } ] }
            """);
        var preset = Assert.Single(new BattlePresetCatalog(_dir, TestProfiles.Catalog).All);
        Assert.Equal((width, height), (preset.GridWidth, preset.GridHeight));
    }

    [Fact]
    public void DuplicateIds_AreRejected()
    {
        Write("a.json", Valid);
        Write("b.json", Valid);
        var ex = Assert.Throws<InvalidDataException>(() => new BattlePresetCatalog(_dir, TestProfiles.Catalog));
        Assert.Contains("'duel'", ex.Message);
    }
}
