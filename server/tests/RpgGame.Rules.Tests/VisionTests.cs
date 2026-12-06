using System.Text.Json;
using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

/// <summary>
/// Vision (SPRINT_3C V1–V3). <see cref="SharedCase"/> runs <c>contracts/vision-cases.json</c>, which the client's
/// <c>vision-cases.spec.ts</c> runs too.
/// </summary>
public class VisionTests
{
    private static readonly Lazy<CaseFile> SharedCases = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "vision-cases.json");
        return JsonSerializer.Deserialize<CaseFile>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("vision-cases.json is empty");
    });

    public static IEnumerable<object[]> SharedCaseNames() => SharedCases.Value.Cases.Select(c => new object[] { c.Name });

    [Theory]
    [MemberData(nameof(SharedCaseNames))]
    public void SharedCase(string name)
    {
        var c = SharedCases.Value.Cases.Single(x => x.Name == name);
        var map = (c.Terrain is { } rows ? BattleMap.Parse(rows) : BattleMap.Open(c.Grid![0], c.Grid[1])).WithHeights(c.Heights);
        Assert.Equal(c.Sees, Vision.Sees(map, new GridPosition(c.From[0], c.From[1]), c.Vision, new GridPosition(c.To[0], c.To[1])));
    }

    [Fact]
    public void SharedCases_HaveUniqueNames() =>
        Assert.Equal(SharedCases.Value.Cases.Count, SharedCases.Value.Cases.Select(c => c.Name).Distinct().Count());

    [Fact]
    public void Profile_DefaultsToVision8() => Assert.Equal(8, CombatProfile.Default.VisionRange);

    [Fact]
    public void RangeOf_Standing_IsTheProfileVision()
    {
        var c = Hero("a", 0, 0, vision: 10);
        Assert.Equal(10, Vision.RangeOf(c));
    }

    [Theory]
    [InlineData(CombatantStatus.Downed, 1)]
    [InlineData(CombatantStatus.Stable, 1)]
    [InlineData(CombatantStatus.Dead, 0)]
    public void RangeOf_Fallen_SeesAdjacentOrNothing(CombatantStatus status, int expected)
    {
        var c = Hero("a", 0, 0, vision: 10) with { Status = status };
        Assert.Equal(expected, Vision.RangeOf(c));
    }

    [Fact]
    public void SeenBy_ReturnsEnemiesInSight_InCombatantOrder()
    {
        var state = new EncounterState(BattleMap.Parse([
            "..........",
            "....#.....",
            "..........",
        ]), [
            Goblin("far", 9, 0),          // 9 away: out of range 6
            Hero("hero", 0, 1, vision: 6),
            Goblin("behind-wall", 6, 1),  // in range, behind the wall at (4, 1)
            Goblin("near", 3, 2),
            Hero("ally", 1, 0, vision: 1), // allies are never "seen"; vision 1 adds nothing
        ]);

        Assert.Equal(["near"], Vision.SeenBy(state, ["hero"]));
        Assert.Equal(["near"], Vision.SeenBy(state, ["hero", "ally"]));
    }

    [Fact]
    public void SeenBy_UnionOfSources()
    {
        var state = new EncounterState(10, 3, [
            Hero("a", 0, 0, vision: 3),
            Hero("b", 9, 0, vision: 3),
            Goblin("g1", 2, 2),
            Goblin("g2", 7, 2),
            Goblin("g3", 5, 0),
        ]);

        Assert.Equal(["g1"], Vision.SeenBy(state, ["a"]));
        Assert.Equal(["g1", "g2"], Vision.SeenBy(state, ["a", "b"]));
    }

    [Fact]
    public void SeenBy_SkipsHiddenEnemies_EvenInsideVision()
    {
        // SPRINT_3C H1: a Hidden enemy isn't seen, however close; its own side still sees it.
        var state = new EncounterState(10, 3, [
            Hero("a", 0, 0, vision: 8),
            Goblin("visible", 2, 0),
            Goblin("lurker", 1, 1) with { Hidden = true },
        ]);

        Assert.Equal(["visible"], Vision.SeenBy(state, ["a"]));
        Assert.Equal(["a"], Vision.SeenBy(state, ["visible"]));
    }

    [Fact]
    public void SeenBy_DownedSourceSeesOnlyAdjacent_DeadSeesNothing()
    {
        var state = new EncounterState(10, 3, [
            Hero("downed", 0, 0, vision: 8) with { Status = CombatantStatus.Downed, Hp = 0 },
            Hero("dead", 9, 2, vision: 8) with { Status = CombatantStatus.Dead, Hp = 0 },
            Goblin("adjacent", 1, 1),
            Goblin("two-away", 2, 0),
            Goblin("next-to-dead", 8, 2),
        ]);

        Assert.Equal(["adjacent"], Vision.SeenBy(state, ["downed", "dead"]));
    }

    [Fact]
    public void SeenBy_HighGroundExtendsVision()
    {
        var map = BattleMap.Open(8, 1).WithHeights(["20000000"]);
        var state = new EncounterState(map, [Hero("tower", 0, 0, vision: 4), Goblin("g", 6, 0)]);
        Assert.Equal(["g"], Vision.SeenBy(state, ["tower"]));
    }

    private static CombatantState Hero(string id, int x, int y, int vision) =>
        new(id, id, 20, CombatProfile.Default with { VisionRange = vision }, new GridPosition(x, y)) { Team = "party" };

    private static CombatantState Goblin(string id, int x, int y) =>
        new(id, id, 10, CombatProfile.Default, new GridPosition(x, y)) { Team = "enemy" };

    private sealed record CaseFile(List<Case> Cases);

    private sealed record Case(string Name, List<string>? Terrain, int[]? Grid, int[] From, int Vision, int[] To, bool Sees, List<string>? Heights = null);
}
