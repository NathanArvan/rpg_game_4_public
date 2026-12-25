using RpgGame.Api.CombatProfiles;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

public class CombatProfileCatalogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("profiles-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string json)
    {
        var path = Path.Combine(_dir, "profiles.json");
        File.WriteAllText(path, json);
        return path;
    }

    private const string Defaults = """
        { "id": "skirmisher", "name": "S", "hp": 1, "move": 1, "speed": 1, "dodge": 1, "damage": "d4" },
        { "id": "grunt", "name": "G", "hp": 1, "move": 1, "speed": 1, "dodge": 1, "damage": "d4" }
        """;

    [Fact]
    public void ShippedProfiles_Load_AndDifferMeaningfully()
    {
        var catalog = TestProfiles.Catalog;
        Assert.Equal(CombatProfileCatalog.DefaultPartyId, catalog.DefaultParty.Id);
        Assert.Equal(CombatProfileCatalog.DefaultEnemyId, catalog.DefaultEnemy.Id);
        foreach (var id in new[] { "bruiser", "skirmisher", "scout", "grunt", "brute" })
            Assert.NotNull(catalog.Find(id));

        // Speed tiebreaks and movement only matter if profiles differ (roadmap 3B.1).
        var party = catalog.All.Where(p => p.Side == "party").ToList();
        Assert.Equal(party.Count, party.Select(p => p.Speed).Distinct().Count());
        Assert.True(party.Select(p => p.MovementRange).Distinct().Count() > 1);
    }

    [Fact]
    public void Snapshot_CopiesEveryValue_AndMapsToTheRulesProfile()
    {
        var bruiser = TestProfiles.Catalog.Find("bruiser")!;
        var snapshot = bruiser.Snapshot();
        Assert.Equal(("bruiser", "Bruiser"), (snapshot.ProfileId, snapshot.ProfileName));

        var rules = CombatProfileMapping.ToRules(snapshot);
        Assert.Equal(
            new CombatProfile(bruiser.MaxHp, bruiser.MovementRange, bruiser.Speed, bruiser.MeleeAccuracy,
                bruiser.RangedAccuracy, bruiser.Dodge, DamageDie.Parse(bruiser.BaseDamage), bruiser.MaxAp) { VisionRange = 6 },
            rules with { Abilities = [], Affinities = [], Stamina = null });
        // Stamina values (SPRINT_STAMINA_PROTOTYPE T2) travel with it; only battles with those rules read them.
        Assert.Equal(new StaminaProfile(12, 11, DefenceKind.Block, BlockValue: 2, Poise: 2, Armour: 1, Impact: 3), rules.Stamina);
        // The loadout (3B.3) is copied in full and reaches the rules engine, and so are the ley affinities (3M.5).
        Assert.Equal(["power_strike", "cleave"], rules.Abilities.Select(a => a.Id));
        Assert.Equal(["ravager"], rules.Affinities.Select(a => a.Id));
        Assert.Equal(new Modifiers(DamageDealt: 1, AttackKind: AttackKindFilter.Melee), rules.Affinities[0].PerPower);
        Assert.NotSame(snapshot, bruiser.Snapshot());
        Assert.NotSame(snapshot.Abilities![0], bruiser.Snapshot().Abilities![0]);
    }

    [Fact]
    public void ShippedProfiles_HaveVisionRanges_FromTheSprintDoc()
    {
        // SPRINT_3C V3: Scout 10, Skirmisher 8, Bruiser 6, Grunt 7, Brute 6.
        var vision = TestProfiles.Catalog.All.ToDictionary(p => p.Id, p => p.Snapshot().VisionRange);
        Assert.Equal(10, vision["scout"]);
        Assert.Equal(8, vision["skirmisher"]);
        Assert.Equal(6, vision["bruiser"]);
        Assert.Equal(7, vision["grunt"]);
        Assert.Equal(6, vision["brute"]);
    }

    [Fact]
    public void ShippedProfiles_HavePerception_FromTheSprintDoc()
    {
        // SPRINT_3C H7: Scout 3, Skirmisher 1, everyone else 0 (stored as null so older rows read the same).
        var stored = TestProfiles.Catalog.All.ToDictionary(p => p.Id, p => p.Snapshot());
        Assert.Equal(3, stored["scout"].Perception);
        Assert.Equal(1, stored["skirmisher"].Perception);
        Assert.Null(stored["bruiser"].Perception);
        Assert.Equal(3, CombatProfileMapping.ToRules(stored["scout"]).Perception);
        Assert.Equal(0, CombatProfileMapping.ToRules(stored["grunt"]).Perception);
    }

    [Fact]
    public void StoredProfileWithoutVisionRange_SeesTheDefault8()
    {
        var stored = TestProfiles.Catalog.Find("scout")!.Snapshot();
        stored.VisionRange = null; // a row from before 3C
        Assert.Equal(8, CombatProfileMapping.ToRules(stored).VisionRange);
    }

    [Fact]
    public void ShippedProfiles_HaveApBudgets_ThatDiffer()
    {
        var all = TestProfiles.Catalog.All;
        Assert.All(all, p => Assert.InRange(p.MaxAp, CombatProfileCatalog.MinAp, CombatProfileCatalog.MaxApLimit));
        Assert.True(all.Select(p => p.MaxAp).Distinct().Count() > 1);
        Assert.Equal(all.Select(p => p.MaxAp), all.Select(p => p.Snapshot().MaxAp!.Value));
    }

    [Fact]
    public void StoredProfileWithoutMaxAp_GetsTheDefaultBudget()
    {
        var old = TestProfiles.Catalog.Find("scout")!.Snapshot();
        old.MaxAp = null; // stored before 3B.2
        Assert.Equal(CombatProfile.DefaultMaxAp, CombatProfileMapping.ToRules(old).MaxAp);
    }

    [Fact]
    public void ConditionResist_ShipsOnTheBruteOnly_AndReachesTheRulesProfile()
    {
        var all = TestProfiles.Catalog.All;
        Assert.Equal(["brute"], all.Where(p => p.ConditionResist > 0).Select(p => p.Id));
        var brute = TestProfiles.Catalog.Find("brute")!.Snapshot();
        Assert.Equal(25, brute.ConditionResist);
        Assert.Equal(25, CombatProfileMapping.ToRules(brute).ConditionResist);
        brute.ConditionResist = null; // stored before 3B.4 PR 2
        Assert.Equal(0, CombatProfileMapping.ToRules(brute).ConditionResist);
    }

    [Fact]
    public void MissingStoredProfile_MapsToTheDefault() =>
        Assert.Equal(CombatProfile.Default, CombatProfileMapping.ToRules(null));

    [Fact]
    public void OptionalFields_Default()
    {
        var p = Assert.Single(CombatProfileCatalog.Load(Write("""
            { "profiles": [ { "id": "x", "name": "X", "hp": 5, "move": 3, "speed": 9, "dodge": 11, "damage": "d6" } ] }
            """)));
        Assert.Equal(("any", "", 0, 0, CombatProfile.DefaultMaxAp, 0), (p.Side, p.Description, p.MeleeAccuracy, p.RangedAccuracy, p.MaxAp, p.ConditionResist));
    }

    [Theory]
    [InlineData("""{ "id": "x", "name": "X", "hp": 0, "move": 3, "speed": 9, "dodge": 11, "damage": "d6" }""", "'hp'")]
    [InlineData("""{ "id": "x", "name": "X", "hp": 5, "move": 0, "speed": 9, "dodge": 11, "damage": "d6" }""", "'move'")]
    [InlineData("""{ "id": "x", "name": "X", "hp": 5, "move": 3, "dodge": 11, "damage": "d6" }""", "'speed'")]
    [InlineData("""{ "id": "x", "name": "X", "hp": 5, "move": 3, "speed": 9, "damage": "d6" }""", "'dodge'")]
    [InlineData("""{ "id": "x", "name": "X", "hp": 5, "move": 3, "speed": 9, "dodge": 11, "damage": "2d6" }""", "'damage'")]
    [InlineData("""{ "id": "x", "name": "X", "side": "ally", "hp": 5, "move": 3, "speed": 9, "dodge": 11, "damage": "d6" }""", "'side'")]
    [InlineData("""{ "name": "X", "hp": 5, "move": 3, "speed": 9, "dodge": 11, "damage": "d6" }""", "'id'")]
    [InlineData("""{ "id": "x", "name": "X", "hp": 5, "move": 3, "speed": 9, "dodge": 11, "damage": "d6", "ap": 0 }""", "'ap'")]
    [InlineData("""{ "id": "x", "name": "X", "hp": 5, "move": 3, "speed": 9, "dodge": 11, "damage": "d6", "ap": 11 }""", "'ap'")]
    [InlineData("""{ "id": "x", "name": "X", "hp": 5, "move": 3, "speed": 9, "dodge": 11, "damage": "d6", "conditionResist": 101 }""", "'conditionResist'")]
    [InlineData("""{ "id": "x", "name": "X", "hp": 5, "move": 3, "speed": 9, "dodge": 11, "damage": "d6", "conditionResist": -1 }""", "'conditionResist'")]
    public void BrokenProfile_FailsWithTheFileName(string profile, string expected)
    {
        var path = Write($$"""{ "profiles": [ {{profile}} ] }""");
        var ex = Assert.Throws<InvalidDataException>(() => CombatProfileCatalog.Load(path));
        Assert.Contains("profiles.json", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void ShippedProfiles_HaveTheirLeyAffinities()
    {
        // 3M.5 (SPRINT_3M M17): Bruiser and Brute Ravager, Scout Marksman, Skirmisher Mender, Grunt none.
        var catalog = TestProfiles.Catalog;
        string Of(string id) => string.Join(",", catalog.Find(id)!.Affinities.Select(a => a.Id));
        Assert.Equal(("ravager", "ravager", "marksman", "mender", ""),
            (Of("bruiser"), Of("brute"), Of("scout"), Of("skirmisher"), Of("grunt")));
        Assert.Null(catalog.Find("grunt")!.Snapshot().LeyAffinities); // stored only when there are some
        Assert.Equal(["ravager"], catalog.Find("bruiser")!.Snapshot().LeyAffinities!.Select(a => a.Id));
    }

    [Theory]
    [InlineData("\"leyAffinities\": [\"ravager\", \"ravager\"]", "listed twice")]
    [InlineData("\"leyAffinities\": [\"brawler\"]", "unknown ley affinity 'brawler'")]
    public void BadLeyAffinities_AreRejected(string field, string expected)
    {
        var path = Write($$"""{ "profiles": [ {{Defaults}}, { "id": "x", "name": "X", "hp": 1, "move": 1, "speed": 1, "dodge": 1, "damage": "d4", {{field}} } ] }""");
        var ex = Assert.Throws<InvalidDataException>(() => CombatProfileCatalog.FromFile(path, affinities: TestProfiles.Catalog.Affinities));
        Assert.Contains("x", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void DuplicateIds_AreRejected()
    {
        var path = Write($$"""{ "profiles": [ {{Defaults}}, { "id": "grunt", "name": "G2", "hp": 1, "move": 1, "speed": 1, "dodge": 1, "damage": "d4" } ] }""");
        var ex = Assert.Throws<InvalidDataException>(() => CombatProfileCatalog.FromFile(path));
        Assert.Contains("'grunt'", ex.Message);
    }

    [Fact]
    public void MissingDefaultProfile_IsRejected()
    {
        var path = Write("""{ "profiles": [ { "id": "grunt", "name": "G", "hp": 1, "move": 1, "speed": 1, "dodge": 1, "damage": "d4" } ] }""");
        var ex = Assert.Throws<InvalidDataException>(() => CombatProfileCatalog.FromFile(path));
        Assert.Contains("'skirmisher'", ex.Message);
    }
}
