using System.Text.Json;
using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

/// <summary>
/// Line of sight (SPRINT_3M M13). <see cref="SharedCase"/> runs <c>contracts/line-of-sight-cases.json</c>, which the
/// client's <c>line-of-sight-cases.spec.ts</c> runs too, each case both ways round.
/// </summary>
public class LineOfSightTests
{
    private static readonly Lazy<CaseFile> SharedCases = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "line-of-sight-cases.json");
        return JsonSerializer.Deserialize<CaseFile>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("line-of-sight-cases.json is empty");
    });

    public static IEnumerable<object[]> SharedCaseNames() => SharedCases.Value.Cases.Select(c => new object[] { c.Name });

    [Theory]
    [MemberData(nameof(SharedCaseNames))]
    public void SharedCase(string name)
    {
        var c = SharedCases.Value.Cases.Single(x => x.Name == name);
        var map = (c.Terrain is { } rows ? BattleMap.Parse(rows) : BattleMap.Open(c.Grid![0], c.Grid[1])).WithHeights(c.Heights);
        var from = new GridPosition(c.From[0], c.From[1]);
        var to = new GridPosition(c.To[0], c.To[1]);
        Assert.Equal(c.Clear, LineOfSight.Clear(map, from, to));
        Assert.Equal(c.Clear, LineOfSight.Clear(map, to, from)); // symmetric
    }

    [Fact]
    public void SharedCases_HaveUniqueNames() =>
        Assert.Equal(SharedCases.Value.Cases.Count, SharedCases.Value.Cases.Select(c => c.Name).Distinct().Count());

    [Fact]
    public void IsSymmetric_ForEveryPairOfCells()
    {
        var map = BattleMap.Parse([
            "..#.....",
            "....#...",
            ".#...#..",
            "......#.",
            "..##....",
            "........",
        ]);
        for (int ay = 0; ay < map.Height; ay++)
        for (int ax = 0; ax < map.Width; ax++)
        for (int by = 0; by < map.Height; by++)
        for (int bx = 0; bx < map.Width; bx++)
        {
            GridPosition a = new(ax, ay), b = new(bx, by);
            Assert.True(LineOfSight.Clear(map, a, b) == LineOfSight.Clear(map, b, a), $"{a} ↔ {b}");
        }
    }

    [Fact]
    public void OpenMap_SeesEverything()
    {
        var map = BattleMap.Open(12, 12);
        Assert.True(LineOfSight.Clear(map, new GridPosition(0, 0), new GridPosition(11, 7)));
        Assert.True(LineOfSight.Clear(map, new GridPosition(11, 0), new GridPosition(0, 11)));
    }

    private sealed record CaseFile(List<Case> Cases);

    private sealed record Case(string Name, List<string>? Terrain, int[]? Grid, int[] From, int[] To, bool Clear, List<string>? Heights = null);
}
