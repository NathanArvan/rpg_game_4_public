using RpgGame.Api.Classes;

namespace RpgGame.Api.Tests;

/// <summary>The class catalog (H2.1, SPRINT_H2_1 K1, K2): the shipped classes, and each validation message.</summary>
public class ClassCatalogTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("classes-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static ClassCatalog Shipped => TestProfiles.Catalog.Classes;

    /// <summary>A small valid class against the shipped abilities, affinities and traits; tests swap one piece for a broken one.</summary>
    private const string Valid = """
        { "id": "tester", "name": "Tester", "role": "Tests", "description": "d", "primaryAccuracy": "melee",
          "base": { "hp": 20, "move": 5, "speed": 10, "meleeAccuracy": 1, "rangedAccuracy": 0, "dodge": 10, "damage": "d6", "ap": 4 },
          "perLevel": { "hp": 3 },
          "abilities": ["shield_bash", "twin_shot"],
          "traits": ["steadfast"],
          "leyAffinities": ["warden"],
          "proficiencies": { "weapons": ["light"], "armour": ["light"] },
          "levels": {
            "2": { "choice": ["parry", "stoneskin"] },
            "3": { "gain": { "abilities": ["volley"], "meleeAccuracy": 1 } },
            "4": { "choice": ["trait:unyielding", "affinity:ravager"] },
            "5": {},
            "6": { "gain": { "meleeAccuracy": 1 }, "choice": ["shield_bash_2", "twin_shot_2"] },
            "7": {},
            "8": { "gain": { "dodge": 1 } },
            "9": { "gain": { "meleeAccuracy": 1 } },
            "10": { "choice": ["volley_2", "trait:last_stand"] }
          } }
        """;

    private ClassCatalog Load(string classJson)
    {
        var path = Path.Combine(_dir, "classes.json");
        File.WriteAllText(path, $$"""{ "classes": [ {{classJson}} ] }""");
        return ClassCatalog.FromFile(path, Shipped.Abilities, Shipped.Affinities, Shipped.Traits);
    }

    private void Fails(string classJson, string expected)
    {
        var ex = Assert.Throws<InvalidDataException>(() => Load(classJson));
        Assert.Contains("tester", ex.Message);
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void ShippedClasses_Load_WithEveryLevel()
    {
        Assert.Equal(["vanguard", "ranger", "reaver", "rogue", "mystic", "arcanist"], Shipped.All.Select(c => c.Id));
        // Every ley affinity belongs to exactly one class (CP8).
        Assert.Equal(Shipped.Affinities.All.Select(a => a.Id).Order(), Shipped.All.Select(c => c.LeyAffinities[0]).Order());
        Assert.Equal(["tend_wounds"], Shipped.Find("mystic")!.WorldTraits);
        foreach (var c in Shipped.All)
        {
            Assert.Equal(Enumerable.Range(2, 9), c.Levels.Keys.Order());
            Assert.Single(c.LeyAffinities);
            Assert.NotEmpty(c.WeaponProficiencies);
        }
    }

    [Fact]
    public void ValidClass_Loads()
    {
        var c = Load(Valid).Find("tester")!;
        Assert.Equal("melee", c.PrimaryAccuracy);
        Assert.Equal(8, c.Base["visionRange"]); // defaults like a profile
        Assert.Equal(["parry", "stoneskin"], c.Level(2).Choice);
        Assert.Equal(["volley"], c.Level(3).GainAbilities);
    }

    [Theory]
    [InlineData("\"primaryAccuracy\": \"melee\"", "\"primaryAccuracy\": \"magic\"", "'primaryAccuracy' must be")]
    [InlineData("\"hp\": 20, ", "", "'base': 'hp' is required")]
    [InlineData("\"damage\": \"d6\", ", "", "'base': 'damage' is required")]
    [InlineData("\"damage\": \"d6\"", "\"damage\": \"big\"", "'damage' must be a die")]
    [InlineData("\"ap\": 4 }", "\"ap\": 4, \"armor\": 2 }", "'base': unknown field 'armor'")]
    [InlineData("\"ap\": 4 }", "\"ap\": 40 }", "'ap' must be between")]
    [InlineData("\"perLevel\": { \"hp\": 3 }", "\"perLevel\": { \"hitpoints\": 3 }", "'perLevel': unknown field 'hitpoints'")]
    [InlineData("\"weapons\": [\"light\"]", "\"weapons\": [\"sword\"]", "'sword' isn't a weapon category")]
    [InlineData("\"armour\": [\"light\"]", "\"armour\": [\"plate\"]", "'plate' isn't an armour category")]
    [InlineData("\"5\": {},", "", "level 5 is missing")]
    [InlineData("\"5\": {},", "\"5\": {}, \"11\": {},", "'11' isn't a level from 2 to 10")]
    [InlineData("\"5\": {},", "\"5\": {}, \"1\": {},", "'1' isn't a level from 2 to 10")]
    [InlineData("\"choice\": [\"parry\", \"stoneskin\"]", "\"choice\": [\"parry\"]", "level 2: 'choice' must offer 2 or 3 options (it offers 1)")]
    [InlineData("\"choice\": [\"parry\", \"stoneskin\"]", "\"choice\": [\"parry\", \"stoneskin\", \"dash\", \"hide\"]", "must offer 2 or 3 options (it offers 4)")]
    [InlineData("\"choice\": [\"parry\", \"stoneskin\"]", "\"choice\": [\"parry\", \"parry\"]", "lists an option twice")]
    [InlineData("\"choice\": [\"parry\", \"stoneskin\"]", "\"choice\": [\"parry\", \"skill:stoneskin\"]", "'skill:stoneskin' must be an ability id")]
    [InlineData("\"gain\": { \"dodge\": 1 }", "\"gain\": { \"dodgee\": 1 }", "level 8: 'gain': unknown field 'dodgee'")]
    [InlineData("\"9\": { \"gain\": { \"meleeAccuracy\": 1 } }", "\"9\": {}", "level 9: the gain should raise the primary accuracy")]
    public void BrokenClassFile_NamesTheClassAndField(string find, string replace, string expected)
    {
        Assert.Contains(find, Valid);
        Fails(Valid.Replace(find, replace), expected);
    }

    [Theory]
    [InlineData("\"abilities\": [\"shield_bash\", \"twin_shot\"]", "\"abilities\": [\"shield_bash\", \"fireball\"]", "'abilities': unknown ability 'fireball'")]
    [InlineData("\"traits\": [\"steadfast\"]", "\"traits\": [\"brave\"]", "'traits': unknown trait 'brave'")]
    [InlineData("\"leyAffinities\": [\"warden\"]", "\"leyAffinities\": [\"sorcerer\"]", "unknown ley affinity 'sorcerer'")]
    [InlineData("\"abilities\": [\"volley\"]", "\"abilities\": [\"volley_x\"]", "level 3: 'gain': unknown ability 'volley_x'")]
    [InlineData("\"choice\": [\"parry\", \"stoneskin\"]", "\"choice\": [\"parry\", \"rock_skin\"]", "level 2: 'choice': unknown ability 'rock_skin'")]
    [InlineData("\"trait:unyielding\"", "\"trait:stubborn\"", "level 4: 'choice': unknown trait 'stubborn'")]
    [InlineData("\"affinity:ravager\"", "\"affinity:berserker\"", "level 4: 'choice': unknown ley affinity 'berserker'")]
    [InlineData("\"affinity:ravager\"", "\"affinity:warden\"", "'affinity:warden' is the class's own ley affinity")]
    [InlineData("\"abilities\": [\"shield_bash\", \"twin_shot\"]", "\"abilities\": [\"shield_bash\", \"twin_shot_2\"]", "'twin_shot_2' upgrades 'twin_shot', so it can't be a level-1 ability")]
    [InlineData("\"shield_bash_2\", \"twin_shot_2\"", "\"shield_bash_2\", \"mark_2\"", "level 6: 'mark_2' upgrades 'mark', which the class can't have before level 6")]
    [InlineData("\"abilities\": [\"volley\"]", "\"abilities\": [\"brace\"]", "level 10: 'volley_2' upgrades 'volley', which the class can't have before level 10")]
    public void BrokenReference_NamesTheClassAndLevel(string find, string replace, string expected)
    {
        Assert.Contains(find, Valid);
        Fails(Valid.Replace(find, replace), expected);
    }

    [Fact]
    public void UpgradeOfAChoiceOfferedEarlier_IsReachableOnSomePath()
    {
        // Mark offered at level 2 (as an option), Mark II at level 6: fine even though the default path doesn't take it.
        var c = Load(Valid.Replace("\"parry\", \"stoneskin\"", "\"parry\", \"mark\"").Replace("\"shield_bash_2\", \"twin_shot_2\"", "\"shield_bash_2\", \"mark_2\""));
        Assert.Contains("mark_2", c.Find("tester")!.Level(6).Choice);
    }

    [Fact]
    public void WorldTraits_AreListedAndSkipped()
    {
        var c = Load(Valid.Replace("\"traits\": [\"steadfast\"]", "\"traits\": [\"steadfast\"], \"worldTraits\": [\"tend_wounds\"]"));
        Assert.Equal(["tend_wounds"], c.Find("tester")!.WorldTraits);
    }

    [Fact]
    public void TwoClassesWithOneId_AreRejected()
    {
        var path = Path.Combine(_dir, "classes.json");
        File.WriteAllText(path, $$"""{ "classes": [ {{Valid}}, {{Valid}} ] }""");
        Assert.Contains("'tester'", Assert.Throws<InvalidDataException>(
            () => ClassCatalog.FromFile(path, Shipped.Abilities, Shipped.Affinities, Shipped.Traits)).Message);
    }
}
