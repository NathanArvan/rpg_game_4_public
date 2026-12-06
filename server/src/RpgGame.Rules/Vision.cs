namespace RpgGame.Rules;

/// <summary>
/// Vision (Phase 3C, SPRINT_3C V2): who sees which cell. One rule, used everywhere: the per-viewer filters in the Api and
/// the client's fog (<c>client/src/app/rules/vision.ts</c>, pinned by <c>contracts/vision-cases.json</c>).
/// </summary>
/// <remarks>
/// A viewer at <c>a</c> sees <c>b</c> when <c>b</c> is within its vision range (Chebyshev) plus the height bonus ranged
/// attacks get (<see cref="Elevation.RangeBonus"/>: +1 a level above, max +3), and <see cref="LineOfSight.Clear"/>.
/// Combatants never block sight. Vision doesn't affect resolution: it decides only what each player is told.
/// </remarks>
public static class Vision
{
    /// <summary>Whether a viewer at <paramref name="from"/> with <paramref name="visionRange"/> sees <paramref name="to"/>.</summary>
    public static bool Sees(BattleMap map, GridPosition from, int visionRange, GridPosition to)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (from == to) return true;
        if (visionRange <= 0) return false;
        return Elevation.WithinRange(map, from, to, visionRange) && LineOfSight.Clear(map, from, to);
    }

    /// <summary>
    /// How far a combatant sees right now (V1): its effective vision range when standing, adjacent cells only
    /// (<see cref="RulesConfig.DownedVisionRange"/>) when Downed or Stable, nothing when dead.
    /// </summary>
    public static int RangeOf(CombatantState combatant) => combatant.Status switch
    {
        CombatantStatus.Standing => ConditionMath.EffectiveVisionRange(combatant.Profile, combatant.Conditions),
        CombatantStatus.Downed or CombatantStatus.Stable => RulesConfig.DownedVisionRange,
        _ => 0,
    };

    /// <summary>Whether <paramref name="viewer"/> sees the cell <paramref name="to"/> from where it stands.</summary>
    public static bool CombatantSees(BattleMap map, CombatantState viewer, GridPosition to)
    {
        if (viewer.Position is not { } from || viewer.Status == CombatantStatus.Dead) return false;
        return Sees(map, from, RangeOf(viewer), to);
    }

    /// <summary>
    /// The enemies (of any source) that the <paramref name="sourceIds"/> see at the state's positions, in combatant order.
    /// Combatants with no position are never seen, and neither are Hidden enemies (SPRINT_3C H1), even inside vision.
    /// </summary>
    public static IReadOnlyList<string> SeenBy(EncounterState state, IEnumerable<string> sourceIds)
    {
        ArgumentNullException.ThrowIfNull(state);
        var ids = sourceIds.ToHashSet();
        var sources = state.Combatants.Where(c => ids.Contains(c.Id)).ToList();
        var seen = new List<string>();
        foreach (var target in state.Combatants)
        {
            if (ids.Contains(target.Id) || target.Position is not { } cell) continue;
            if (target.Hidden && !sources.Any(s => Relations.Between(s, target) == Relation.Ally)) continue;
            if (sources.Any(s => Relations.Between(s, target) == Relation.Enemy && CombatantSees(state.Map, s, cell)))
                seen.Add(target.Id);
        }
        return seen;
    }
}
