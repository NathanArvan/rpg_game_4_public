using System.Text.Json;
using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

/// <summary>
/// The shared pathfinder (SPRINT_3M M8–M12). <see cref="SharedCase"/> runs <c>contracts/pathfinding-cases.json</c>, which the
/// client's <c>pathfinding-cases.spec.ts</c> runs too, so the two can't drift apart.
/// </summary>
public class PathfinderTests
{
    private static GridPosition P(int x, int y) => new(x, y);

    private static readonly Lazy<CaseFile> SharedCases = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "pathfinding-cases.json");
        return JsonSerializer.Deserialize<CaseFile>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException("pathfinding-cases.json is empty");
    });

    public static IEnumerable<object[]> SharedCaseNames() => SharedCases.Value.Cases.Select(c => new object[] { c.Name });

    [Theory]
    [MemberData(nameof(SharedCaseNames))]
    public void SharedCase(string name)
    {
        var c = SharedCases.Value.Cases.Single(x => x.Name == name);
        var map = (c.Terrain is { } rows ? BattleMap.Parse(rows) : BattleMap.Open(c.Grid![0], c.Grid[1])).WithHeights(c.Heights);
        var bodies = (c.Bodies ?? []).Select(Cell).ToHashSet();
        var obstacles = new PathObstacles(
            (c.Blocked ?? []).Select(Cell).ToHashSet(),
            (c.NoEnd ?? []).Select(Cell).Concat(bodies).ToHashSet(),
            bodies);
        var from = Cell(c.From);
        var to = Cell(c.To);

        var path = c.Mode == "toward"
            ? Pathfinder.PathToward(map, from, to, obstacles)
            : Pathfinder.Path(map, from, to, obstacles);

        var expected = c.Path?.Select(Cell).ToList();
        Assert.Equal(expected, path);
        if (c.Mode != "toward")
            Assert.Equal(c.Cost, Pathfinder.Cost(map, from, to, obstacles));
    }

    [Fact]
    public void TerrainTable_MatchesTheFixture()
    {
        // contracts/terrain-types.json is what the client's shared-fixture specs path with (SPRINT_3M M20).
        var path = Path.Combine(AppContext.BaseDirectory, "terrain-types.json");
        var file = JsonSerializer.Deserialize<TerrainFile>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(
            RulesConfig.Terrain.Select(t => new TerrainRow(t.Code.ToString(), t.Name, t.MoveCost, t.BlocksMovement, t.BlocksSight)),
            file.TerrainTypes);
        Assert.Equal(RulesConfig.BodyMoveCost, file.BodyMoveCost);
        // The elevation numbers (SPRINT_3M M21) the client's pathfinder and planning previews use.
        Assert.Equal(new ElevationRow(RulesConfig.SlopeUpCost, RulesConfig.MaxMeleeHeightDifference,
            RulesConfig.HighGroundAccuracy, RulesConfig.MaxHeightRangeBonus), file.Elevation);
    }

    [Fact]
    public void Terrain_FlagsAndCostsAgree()
    {
        foreach (var t in RulesConfig.Terrain)
            Assert.Equal(t.BlocksMovement, t.MoveCost is null);
    }

    [Fact]
    public void SharedCases_HaveUniqueNames() =>
        Assert.Equal(SharedCases.Value.Cases.Count, SharedCases.Value.Cases.Select(c => c.Name).Distinct().Count());

    [Fact]
    public void OpenMap_EveryPathIsTheOldChebyshevPath()
    {
        // M9: on an open map with nobody in the way, the pathfinder walks diagonally while both axes differ, then straight.
        var map = BattleMap.Open(9, 9);
        for (int a = 0; a < 81; a++)
            for (int b = 0; b < 81; b++)
            {
                var from = P(a % 9, a / 9);
                var to = P(b % 9, b / 9);
                var expected = new List<GridPosition> { from };
                var cur = from;
                while (cur != to)
                {
                    cur = P(cur.X + Math.Sign(to.X - cur.X), cur.Y + Math.Sign(to.Y - cur.Y));
                    expected.Add(cur);
                }
                Assert.Equal(expected, Pathfinder.Path(map, from, to));
            }
    }

    [Fact]
    public void Reachable_RespectsBudgetWallsAndObstacles()
    {
        var map = BattleMap.Parse(["....", ".#..", "...."]);
        var cells = Pathfinder.Reachable(map, P(0, 0), 2, new PathObstacles(new HashSet<GridPosition> { P(2, 0) }, new HashSet<GridPosition>()));

        Assert.Equal(0, cells[P(0, 0)]);
        Assert.Equal(1, cells[P(1, 0)]);
        Assert.Equal(2, cells[P(0, 2)]);
        Assert.False(cells.ContainsKey(P(1, 1)));  // wall
        Assert.False(cells.ContainsKey(P(2, 0)));  // blocked
        Assert.False(cells.ContainsKey(P(1, 2)));  // can't cut the wall's corner from (0,1): (0,0)→(0,1)→(0,2)→(1,2) is 3
    }

    [Fact]
    public void Path_FromAnObstacleCell_StillLeavesIt()
    {
        // A mover listed among the obstacles (a state saved with two on one cell) can still walk out.
        var map = BattleMap.Open(5, 5);
        var obstacles = new PathObstacles(new HashSet<GridPosition> { P(0, 0) }, new HashSet<GridPosition>());
        Assert.Equal([P(0, 0), P(1, 0), P(2, 0)], Pathfinder.Path(map, P(0, 0), P(2, 0), obstacles));
    }

    [Fact]
    public void Parse_NamesTheBadRowAndColumn()
    {
        Assert.Contains("row 1, column 2", Assert.Throws<FormatException>(() => BattleMap.Parse(["....", "..?."])).Message);
        Assert.Contains("row 1 is 3 cells long", Assert.Throws<FormatException>(() => BattleMap.Parse(["....", "..."])).Message);
        Assert.Throws<FormatException>(() => BattleMap.Parse([]));
    }

    [Fact]
    public void LargeMap_PathsAreQuick()
    {
        // M8 / Risks: Dijkstra over a 60×60 map, many times, stays cheap.
        var rows = Enumerable.Range(0, 60).Select(y => y % 6 == 3 ? new string('#', 59) + "." : new string('.', 60)).ToList();
        var map = BattleMap.Parse(rows);
        Assert.NotNull(Pathfinder.Path(map, P(0, 0), P(59, 59))); // warm up (JIT) outside the timing
        // Wall-clock time on a shared CI runner is noisy (other tests run in parallel), and noise only adds time: time three
        // batches and judge the fastest. A real slowdown makes every batch slow.
        long best = long.MaxValue;
        for (int batch = 0; batch < 3; batch++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 200; i++) Assert.NotNull(Pathfinder.Path(map, P(0, 0), P(i % 60, 59)));
            best = Math.Min(best, sw.ElapsedMilliseconds);
        }
        Assert.True(best < 2000, $"200 paths took {best} ms (fastest of 3 batches)");
    }

    private static GridPosition Cell(int[] xy) => new(xy[0], xy[1]);

    private sealed record CaseFile(List<Case> Cases);

    private sealed record Case(
        string Name, List<string>? Terrain, int[]? Grid, int[] From, int[] To, List<int[]>? Blocked, List<int[]>? NoEnd,
        List<int[]>? Bodies, string? Mode, List<int[]>? Path, int? Cost, List<string>? Heights = null);

    private sealed record TerrainFile(List<TerrainRow> TerrainTypes, int BodyMoveCost, ElevationRow Elevation);

    private sealed record ElevationRow(int SlopeUpCost, int MaxMeleeHeightDifference, int HighGroundAccuracy, int MaxHeightRangeBonus);

    private sealed record TerrainRow(string Code, string Name, int? MoveCost, bool BlocksMovement, bool BlocksSight);
}
