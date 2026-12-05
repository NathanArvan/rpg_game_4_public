using RpgGame.Api.Ley;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

/// <summary>The ley affinity catalog (3M.5, SPRINT_3M M17): loading, validation, resolving and mapping to the rules engine.</summary>
public class AffinityCatalogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("affinities-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string json)
    {
        var path = Path.Combine(_dir, "affinities.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Fact]
    public void ShippedAffinities_AreTheStartingSix_AndMapToTheRulesEngine()
    {
        var catalog = TestProfiles.Catalog.Affinities;
        Assert.Equal(["ravager", "marksman", "adept", "mender", "warden", "strider"], catalog.All.Select(a => a.Id));

        Assert.Equal(new Modifiers(DamageDealt: 1, AttackKind: AttackKindFilter.Melee), AffinityMapping.ToRules(catalog.Find("ravager")!).PerPower);
        Assert.Equal(new Modifiers(Accuracy: 1, AttackKind: AttackKindFilter.Ranged), AffinityMapping.ToRules(catalog.Find("marksman")!).PerPower);
        Assert.Equal(1, AffinityMapping.ToRules(catalog.Find("adept")!).CooldownReduction);
        Assert.Equal(1, AffinityMapping.ToRules(catalog.Find("mender")!).HealingDone);
        Assert.Equal(new Modifiers(Dodge: 1), AffinityMapping.ToRules(catalog.Find("warden")!).PerPower);
        Assert.Equal(new Modifiers(Movement: 1), AffinityMapping.ToRules(catalog.Find("strider")!).PerPower);
        Assert.All(catalog.All, a => Assert.False(string.IsNullOrWhiteSpace(a.Description)));
    }

    [Theory]
    [InlineData("""{ "name": "X", "perPower": { "dodge": 1 } }""", "'id' is required")]
    [InlineData("""{ "id": "x", "perPower": { "dodge": 1 } }""", "'name' is required")]
    [InlineData("""{ "id": "x", "name": "X" }""", "'perPower' is required")]
    [InlineData("""{ "id": "x", "name": "X", "perPower": {} }""", "must change something")]
    [InlineData("""{ "id": "x", "name": "X", "perPower": { "dodge": 1, "attackKind": "thrown" } }""", "'attackKind' must be")]
    [InlineData("""{ "id": "x", "name": "X", "perPower": { "movement": 1, "attackKind": "melee" } }""", "only applies with")]
    [InlineData("""{ "id": "x", "name": "X", "perPower": { "blocks": ["all"] } }""", "can't 'block'")]
    [InlineData("""{ "id": "x", "name": "X", "perPower": { "cooldownReduction": 9 } }""", "'cooldownReduction' must be between 0 and 5")]
    [InlineData("""{ "id": "x", "name": "X", "perPower": { "healingDone": -1 } }""", "'healingDone' must be between 0 and 5")]
    public void BrokenAffinity_FailsWithTheFileAndAffinity(string affinity, string expected)
    {
        var path = Write($$"""{ "affinities": [ {{affinity}} ] }""");
        var ex = Assert.Throws<InvalidDataException>(() => AffinityCatalog.Load(path));
        Assert.Contains("affinities.json", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void DuplicateIds_AreRejected()
    {
        var path = Write("""{ "affinities": [ { "id": "x", "name": "X", "perPower": { "dodge": 1 } }, { "id": "x", "name": "Y", "perPower": { "ap": 1 } } ] }""");
        Assert.Contains("'x'", Assert.Throws<InvalidDataException>(() => AffinityCatalog.FromFile(path)).Message);
    }

    [Fact]
    public void Resolve_CopiesAndRejectsUnknownOrRepeatedIds()
    {
        var catalog = TestProfiles.Catalog.Affinities;
        var copies = catalog.Resolve(["warden", "ravager"], m => new InvalidDataException(m));
        Assert.Equal(["warden", "ravager"], copies.Select(a => a.Id));
        Assert.NotSame(catalog.Find("warden"), copies[0]);
        Assert.Contains("unknown ley affinity 'brawler'",
            Assert.Throws<InvalidDataException>(() => catalog.Resolve(["brawler"], m => new InvalidDataException(m))).Message);
        Assert.Contains("listed twice",
            Assert.Throws<InvalidDataException>(() => catalog.Resolve(["warden", "warden"], m => new InvalidDataException(m))).Message);
    }
}
