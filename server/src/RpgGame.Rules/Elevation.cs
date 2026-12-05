namespace RpgGame.Rules;

/// <summary>What lies between two neighbouring cells (ELEVATION.md §4): derived from their height difference.</summary>
public enum EdgeKind
{
    /// <summary>The same height.</summary>
    Flat,
    /// <summary>One level apart: passable, +1 movement going up (<see cref="RulesConfig.SlopeUpCost"/>).</summary>
    Slope,
    /// <summary>Two or more levels apart: impassable both ways, and no melee across it.</summary>
    Cliff,
}

/// <summary>
/// Elevation rules (SPRINT_3M M21, ELEVATION.md): every height rule that isn't movement (the pathfinder's
/// <see cref="Pathfinder.StepCost"/> / <see cref="Pathfinder.CanStep"/>) or sight (<see cref="LineOfSight"/>) lives here,
/// so melee reach, the range bonus and the hit bonus are decided in one place. "Higher" always means the attacker's cell
/// minus the target's: <c>Δh = h(attacker) − h(target)</c>. On a flat map every rule here is the old flat one.
/// </summary>
public static class Elevation
{
    /// <summary>The edge between two cells (meant for neighbours): flat, a slope (1 level) or a cliff (2+).</summary>
    public static EdgeKind Edge(BattleMap map, GridPosition a, GridPosition b) =>
        Math.Abs(map.HeightAt(a) - map.HeightAt(b)) switch
        {
            0 => EdgeKind.Flat,
            1 => EdgeKind.Slope,
            _ => EdgeKind.Cliff,
        };

    /// <summary><c>Δh</c>: how many levels <paramref name="from"/> stands above <paramref name="to"/> (negative below).</summary>
    public static int HeightAbove(BattleMap map, GridPosition from, GridPosition to) => map.HeightAt(from) - map.HeightAt(to);

    /// <summary>
    /// Melee reach (M21 #7): within <paramref name="reach"/> (Chebyshev) and at most
    /// <see cref="RulesConfig.MaxMeleeHeightDifference"/> level apart. No melee up or down a cliff. Used by every melee
    /// check: attacks, melee abilities, Stabilize, opportunity attacks, Brace, Intercept and where Charge ends.
    /// </summary>
    public static bool InMeleeReach(BattleMap map, GridPosition a, GridPosition b, int reach) =>
        a.ChebyshevDistanceTo(b) <= reach && Math.Abs(map.HeightAt(a) - map.HeightAt(b)) <= RulesConfig.MaxMeleeHeightDifference;

    /// <summary>The range bonus (M21 #8): +1 per level above the target, at most <see cref="RulesConfig.MaxHeightRangeBonus"/>.</summary>
    public static int RangeBonus(BattleMap map, GridPosition from, GridPosition to) =>
        Math.Clamp(HeightAbove(map, from, to), 0, RulesConfig.MaxHeightRangeBonus);

    /// <summary>
    /// Anything with a range (abilities, Overwatch): Chebyshev distance at most <paramref name="range"/> plus the range
    /// bonus for standing higher.
    /// </summary>
    public static bool WithinRange(BattleMap map, GridPosition from, GridPosition to, int range) =>
        from.ChebyshevDistanceTo(to) <= range + RangeBonus(map, from, to);

    /// <summary>The hit bonus (M21 #6): <see cref="RulesConfig.HighGroundAccuracy"/> when the attacker is higher, else 0.</summary>
    public static int Accuracy(BattleMap map, GridPosition attacker, GridPosition target) =>
        HeightAbove(map, attacker, target) >= 1 ? RulesConfig.HighGroundAccuracy : 0;
}
