using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

/// <summary>Heights on the map and the elevation rules (SPRINT_3M M21, 3M PR 6). Paths and sight are in the shared fixtures.</summary>
public class ElevationTests
{
    private static GridPosition P(int x, int y) => new(x, y);

    [Fact]
    public void WithHeights_ReadsDigits_AndFlatRowsMeanNoHeights()
    {
        var map = BattleMap.Open(3, 2).WithHeights(["012", "900"]);
        Assert.True(map.HasHeights);
        Assert.Equal(2, map.HeightAt(P(2, 0)));
        Assert.Equal(9, map.HeightAt(P(0, 1)));
        Assert.Equal(0, map.HeightAt(P(5, 5))); // off the map
        Assert.False(map.IsPlain);

        var flat = BattleMap.Open(3, 2).WithHeights(["000", "000"]);
        Assert.False(flat.HasHeights);
        Assert.Null(flat.Heights);
        Assert.True(flat.IsPlain);
        Assert.False(BattleMap.Open(3, 2).WithHeights(null).HasHeights);
    }

    [Fact]
    public void WithHeights_NamesTheRowAndColumnOfABadCell()
    {
        var map = BattleMap.Open(3, 2);
        Assert.Contains("row 1, column 2", Assert.Throws<FormatException>(() => map.WithHeights(["000", "00a"])).Message);
        Assert.Contains("row 0 is 2 cells long", Assert.Throws<FormatException>(() => map.WithHeights(["00", "000"])).Message);
        Assert.Contains("has 1 rows", Assert.Throws<FormatException>(() => map.WithHeights(["000"])).Message);
    }

    [Fact]
    public void Heights_SurviveLeyPoints_AndCountForEquality()
    {
        var map = BattleMap.Open(3, 1).WithHeights(["012"])
            .WithLeyPoints([new LeyPointSpec("stone", LeyShape.Point, 1, At: P(0, 0))]);
        Assert.Equal(2, map.HeightAt(P(2, 0)));
        Assert.NotEqual(BattleMap.Open(3, 1), BattleMap.Open(3, 1).WithHeights(["012"]));
        Assert.Equal(BattleMap.Open(3, 1).WithHeights(["012"]), BattleMap.Open(3, 1).WithHeights(["012"]));
    }

    [Fact]
    public void Edge_IsDerivedFromTheHeightDifference()
    {
        var map = BattleMap.Open(4, 1).WithHeights(["0013"]);
        Assert.Equal(EdgeKind.Flat, Elevation.Edge(map, P(0, 0), P(1, 0)));
        Assert.Equal(EdgeKind.Slope, Elevation.Edge(map, P(2, 0), P(1, 0)));
        Assert.Equal(EdgeKind.Cliff, Elevation.Edge(map, P(2, 0), P(3, 0)));
    }

    [Fact]
    public void MeleeReach_NeedsAtMostOneLevel()
    {
        var map = BattleMap.Open(4, 1).WithHeights(["0120"]);
        Assert.True(Elevation.InMeleeReach(map, P(0, 0), P(1, 0), 1));  // slope
        Assert.True(Elevation.InMeleeReach(map, P(2, 0), P(1, 0), 1));  // slope down
        Assert.False(Elevation.InMeleeReach(map, P(2, 0), P(3, 0), 1)); // cliff
        Assert.False(Elevation.InMeleeReach(map, P(0, 0), P(2, 0), 1)); // too far
    }

    [Fact]
    public void RangeBonus_IsOnePerLevelAbove_CappedAtThree()
    {
        var map = BattleMap.Open(12, 1).WithHeights(["520000000000"]);
        Assert.Equal(3, Elevation.RangeBonus(map, P(0, 0), P(11, 0)));
        Assert.Equal(2, Elevation.RangeBonus(map, P(1, 0), P(11, 0)));
        Assert.Equal(0, Elevation.RangeBonus(map, P(11, 0), P(0, 0))); // no penalty from below
        Assert.True(Elevation.WithinRange(map, P(1, 0), P(10, 0), 7));
        Assert.False(Elevation.WithinRange(map, P(1, 0), P(11, 0), 7));
    }

    [Fact]
    public void Accuracy_IsTwoFromAbove_NothingFromBelow()
    {
        var map = BattleMap.Open(3, 1).WithHeights(["310"]);
        Assert.Equal(2, Elevation.Accuracy(map, P(0, 0), P(2, 0)));
        Assert.Equal(2, Elevation.Accuracy(map, P(1, 0), P(2, 0)));
        Assert.Equal(0, Elevation.Accuracy(map, P(2, 0), P(1, 0)));
        Assert.Equal(0, Elevation.Accuracy(BattleMap.Open(3, 1), P(0, 0), P(1, 0)));
    }

    [Fact]
    public void DestinationNear_SkipsCellsAcrossACliffFromTheTarget()
    {
        // The target stands at (2,1), two levels up from everything but the slope at (3,1): Charge ends there.
        var map = BattleMap.Open(5, 3).WithHeights(["00000", "00210", "00000"]);
        Assert.Equal(P(3, 1), RoundResolver.DestinationNear(P(0, 1), P(2, 1), 1, map, _ => true));
        // Standing next to it across the cliff isn't "already in reach".
        Assert.Equal(P(3, 1), RoundResolver.DestinationNear(P(1, 1), P(2, 1), 1, map, _ => true));
    }
}
