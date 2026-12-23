namespace RpgGame.Rules;

// Ley points (3M.5, docs/design/LEY_LINES.md, SPRINT_3M M15–M19). A map lists ley points: sets of cells where ley energy
// surfaces, each with a power and an optional aspect. The list compiles to a per-cell lookup (LeyCell) with the overlap
// rules. A standing combatant on a ley cell is Channeling it; its ley affinities decide what that does, as a derived
// condition that ConditionMath reads like any other but nobody stores.

/// <summary>How a ley point's cells are laid out (LEY_LINES.md §4).</summary>
public enum LeyShape
{
    /// <summary>The one cell <see cref="LeyPointSpec.At"/>.</summary>
    Point,
    /// <summary>Every cell within Chebyshev <see cref="LeyPointSpec.Radius"/> (1–3) of <see cref="LeyPointSpec.At"/>.</summary>
    Area,
    /// <summary>The cells along <see cref="LeyPointSpec.Path"/>'s waypoints, joined by straight Chebyshev segments; a
    /// diagonal step covers a staircase of cells (L18).</summary>
    Line,
    /// <summary>Every floor cell (used sparingly).</summary>
    All,
}

/// <summary>A ley point as authored in a map file (SPRINT_3M M15). <see cref="LeyPoint.FromSpec"/> expands it to cells.</summary>
/// <param name="Power">1–3.</param>
/// <param name="Aspect">One of <see cref="RulesConfig.Aspects"/>, or null for raw energy.</param>
/// <param name="At">Point and area: the centre.</param>
/// <param name="Radius">Area: 1–3.</param>
/// <param name="Path">Line: two or more waypoints.</param>
public sealed record LeyPointSpec(
    string Id,
    LeyShape Shape,
    int Power,
    string? Aspect = null,
    GridPosition? At = null,
    int Radius = 0,
    IReadOnlyList<GridPosition>? Path = null)
{
    public bool Equals(LeyPointSpec? other) =>
        other is not null && Id == other.Id && Shape == other.Shape && Power == other.Power && Aspect == other.Aspect
        && At == other.At && Radius == other.Radius && (Path ?? []).SequenceEqual(other.Path ?? []);

    public override int GetHashCode() => HashCode.Combine(Id, Shape, Power, Aspect, At, Radius);
}

/// <summary>A ley point with its cells expanded (floor cells only, in the order the shape lists them, no repeats).</summary>
public sealed record LeyPoint(string Id, int Power, string? Aspect, IReadOnlyList<GridPosition> Cells)
{
    /// <summary>
    /// Expands an authored ley point on <paramref name="map"/> (SPRINT_3M M15): cells off the map and walls are skipped.
    /// Shared by the resolver, the Api's map validation and (mirrored in <c>rules/ley-field.ts</c>) the client, pinned by
    /// <c>contracts/ley-field-cases.json</c>.
    /// </summary>
    public static LeyPoint FromSpec(LeyPointSpec spec, BattleMap map)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(map);
        var cells = new List<GridPosition>();
        var seen = new HashSet<GridPosition>();
        void Add(GridPosition c)
        {
            if (map.IsPassable(c) && seen.Add(c)) cells.Add(c);
        }

        switch (spec.Shape)
        {
            case LeyShape.Point:
                if (spec.At is { } p) Add(p);
                break;
            case LeyShape.Area:
                if (spec.At is { } c)
                    for (int y = c.Y - spec.Radius; y <= c.Y + spec.Radius; y++)
                        for (int x = c.X - spec.Radius; x <= c.X + spec.Radius; x++)
                            Add(new GridPosition(x, y));
                break;
            case LeyShape.Line:
                foreach (var cell in LineCells(spec.Path ?? []))
                    Add(cell);
                break;
            case LeyShape.All:
                for (int y = 0; y < map.Height; y++)
                    for (int x = 0; x < map.Width; x++)
                        Add(new GridPosition(x, y));
                break;
        }
        return new LeyPoint(spec.Id, spec.Power, spec.Aspect, cells);
    }

    /// <summary>
    /// The cells of a line through <paramref name="waypoints"/> (L18): each segment takes max(|dx|, |dy|) steps, cell i at
    /// the start plus dx·i/n and dy·i/n rounded half away from zero (integer maths); a diagonal step first adds the cell
    /// beside it on the same row (x moves first), so the line is a staircase with no corner-only gaps.
    /// </summary>
    public static IEnumerable<GridPosition> LineCells(IReadOnlyList<GridPosition> waypoints)
    {
        if (waypoints.Count == 0) yield break;
        var previous = waypoints[0];
        yield return previous;
        for (int w = 1; w < waypoints.Count; w++)
        {
            var a = waypoints[w - 1];
            var b = waypoints[w];
            int dx = b.X - a.X, dy = b.Y - a.Y;
            int n = Math.Max(Math.Abs(dx), Math.Abs(dy));
            for (int i = 1; i <= n; i++)
            {
                var next = new GridPosition(a.X + RoundedShare(dx, i, n), a.Y + RoundedShare(dy, i, n));
                if (next.X != previous.X && next.Y != previous.Y)
                    yield return new GridPosition(next.X, previous.Y);
                yield return next;
                previous = next;
            }
        }
    }

    /// <summary>d·i/n rounded half away from zero, in integers.</summary>
    private static int RoundedShare(int d, int i, int n) =>
        Math.Sign(d) * ((2 * Math.Abs(d) * i + n) / (2 * n));

    public bool Equals(LeyPoint? other) =>
        other is not null && Id == other.Id && Power == other.Power && Aspect == other.Aspect && Cells.SequenceEqual(other.Cells);

    public override int GetHashCode() => HashCode.Combine(Id, Power, Aspect, Cells.Count);
}

/// <summary>One aspect present in a ley cell, with its power.</summary>
public sealed record LeyAspect(string Name, int Power);

/// <summary>
/// What a cell carries once the map's ley points are compiled (LEY_LINES.md §3.1): <paramref name="Power"/> is the highest
/// power of any ley point there (what affinities use); <paramref name="Aspects"/> each aspect there with its power, in the
/// order the map first lists them.
/// </summary>
public sealed record LeyCell(int Power, IReadOnlyList<LeyAspect> Aspects)
{
    /// <summary>The power of <paramref name="aspect"/> in this cell, or null if it isn't there.</summary>
    public int? AspectPower(string aspect) => Aspects.FirstOrDefault(a => a.Name == aspect)?.Power;

    public bool Equals(LeyCell? other) => other is not null && Power == other.Power && Aspects.SequenceEqual(other.Aspects);

    public override int GetHashCode() => HashCode.Combine(Power, Aspects.Count);
}

/// <summary>Compiles a map's ley points into a per-cell lookup (SPRINT_3M M15).</summary>
public static class LeyField
{
    /// <summary>
    /// The overlap rules (L3): a cell's power is the highest of any ley point there. For each aspect the strongest point
    /// with it counts. Two opposed aspects (<see cref="RulesConfig.OppositeAspect"/>): the stronger stays and the other isn't
    /// there at all; on a tie the one listed first in the map stays. Different, non-opposed aspects both stay.
    /// </summary>
    public static Dictionary<GridPosition, LeyCell> Compile(IReadOnlyList<LeyPoint> points)
    {
        var byCell = new Dictionary<GridPosition, List<(LeyPoint Point, int Index)>>();
        for (int i = 0; i < points.Count; i++)
            foreach (var cell in points[i].Cells)
                (byCell.TryGetValue(cell, out var list) ? list : byCell[cell] = []).Add((points[i], i));

        var result = new Dictionary<GridPosition, LeyCell>();
        foreach (var (cell, here) in byCell)
        {
            // Strongest point per aspect (first listed on a tie), in order of first appearance.
            var aspects = new List<(string Name, int Power, int Index)>();
            foreach (var (point, index) in here)
            {
                if (point.Aspect is not { } name) continue;
                int at = aspects.FindIndex(a => a.Name == name);
                if (at < 0) aspects.Add((name, point.Power, index));
                else if (point.Power > aspects[at].Power) aspects[at] = (name, point.Power, index);
            }
            // Opposed pairs: the stronger wins, ties to the one listed first.
            var kept = aspects.Where(a =>
            {
                var opposite = RulesConfig.OppositeAspect(a.Name);
                return !aspects.Any(o => o.Name == opposite
                                         && (o.Power > a.Power || (o.Power == a.Power && o.Index < a.Index)));
            }).Select(a => new LeyAspect(a.Name, a.Power)).ToList();
            result[cell] = new LeyCell(here.Max(h => h.Point.Power), kept);
        }
        return result;
    }
}

/// <summary>
/// A ley affinity (LEY_LINES.md §5, SPRINT_3M M17): what Channeling does for a combatant, per point of power. Its
/// <see cref="PerPower"/> uses the condition modifier vocabulary; <see cref="CooldownReduction"/> and
/// <see cref="HealingDone"/> only affinities use.
/// </summary>
/// <param name="CooldownReduction">Rounds off the cooldown of an ability used while Channeling, per power (total capped at
/// <see cref="RulesConfig.MaxLeyCooldownReduction"/>; a cooldown never goes below 1).</param>
/// <param name="HealingDone">Added to each heal effect of an ability, per power (not periodic healing or Stabilize).</param>
public sealed record AffinityDefinition(
    string Id,
    string Name,
    string Description,
    Modifiers PerPower,
    int CooldownReduction = 0,
    int HealingDone = 0);

/// <summary>
/// Channeling (SPRINT_3M M16): the only place that works out what standing on a ley cell does. Pure; used by the resolver,
/// <see cref="PlanValidator"/>, <see cref="EnemyAi"/> and the Api.
/// </summary>
public static class Channeling
{
    /// <summary>Id of the derived Channeling condition (never stored, refreshed, resisted or expired).</summary>
    public const string ConditionId = "channeling";

    /// <summary>The ley cell a combatant is Channeling: standing on one; Downed, Stable and Dead combatants don't Channel.</summary>
    public static LeyCell? CellOf(CombatantState combatant, BattleMap map) =>
        combatant.IsDefeated || combatant.Position is not { } p ? null : map.LeyAt(p);

    /// <summary>
    /// The power Channeling <paramref name="cell"/> gives an action (M16, L10): the cell's power, or for an ability tagged
    /// with an aspect present in the cell, the higher of that and the aspect's power + 1 (at most
    /// <see cref="RulesConfig.MaxLeyPower"/>). Defensive modifiers and budgets have no ability: they use the cell's power.
    /// Plus the Channeler's <see cref="CombatProfile.ChannelingPowerBonus"/> (SPRINT_H2_1 T7), still at most the max.
    /// </summary>
    public static int PowerFor(LeyCell cell, AbilityDefinition? ability, CombatProfile profile) =>
        WithBonus(PowerFor(cell, ability), profile);

    /// <summary>
    /// A power plus the Channeler's <see cref="CombatProfile.ChannelingPowerBonus"/> (SPRINT_H2_1 T7: Ley-Touched), at most
    /// <see cref="RulesConfig.MaxLeyPower"/>; only while Channeling (power 1 or more before the bonus).
    /// </summary>
    public static int WithBonus(int power, CombatProfile profile) =>
        power <= 0 || profile.ChannelingPowerBonus == 0 ? power : Math.Min(RulesConfig.MaxLeyPower, power + profile.ChannelingPowerBonus);

    /// <summary>The power of <paramref name="cell"/> for <paramref name="ability"/>, before any Channeler's bonus.</summary>
    public static int PowerFor(LeyCell cell, AbilityDefinition? ability)
    {
        int power = cell.Power;
        if (ability is null) return power;
        foreach (var aspect in cell.Aspects)
            if (ability.Tags.Contains(aspect.Name))
                power = Math.Max(power, Math.Min(RulesConfig.MaxLeyPower, aspect.Power + 1));
        return power;
    }

    /// <summary>
    /// The derived Channeling condition at <paramref name="power"/>: one entry per affinity (each its own
    /// <see cref="AffinityDefinition.PerPower"/> × power, so an affinity's attack-kind filter applies only to its own
    /// numbers), all with id <see cref="ConditionId"/> and named after every affinity ("Channeling: Ravager, Marksman").
    /// Empty without affinities or power. Added to the conditions <see cref="ConditionMath"/> reads.
    /// </summary>
    public static IReadOnlyList<ActiveCondition> Conditions(IReadOnlyList<AffinityDefinition> affinities, int power)
    {
        if (affinities.Count == 0 || power <= 0) return [];
        var name = "Channeling: " + string.Join(", ", affinities.Select(a => a.Name));
        return affinities
            .Select(a => new ActiveCondition(
                new ConditionDefinition(ConditionId, name, Harmful: false, Tags: [], Scale(a.PerPower, power)), RoundsLeft: 0))
            .ToList();
    }

    /// <summary>Rounds Channeling takes off an ability's cooldown (M17): summed over affinities, capped.</summary>
    public static int CooldownReduction(IReadOnlyList<AffinityDefinition> affinities, int power) =>
        power <= 0 ? 0 : Math.Min(RulesConfig.MaxLeyCooldownReduction, Math.Max(0, affinities.Sum(a => a.CooldownReduction) * power));

    /// <summary>Healing Channeling adds to each heal effect (M17): summed over affinities.</summary>
    public static int HealingDone(IReadOnlyList<AffinityDefinition> affinities, int power) =>
        power <= 0 ? 0 : affinities.Sum(a => a.HealingDone) * power;

    /// <summary>
    /// A combatant's conditions plus Channeling where it stands, at the cell's power: what its round budgets come from (M16:
    /// movement and AP from where it stands at the start of the round, like conditions' budget changes).
    /// </summary>
    public static IReadOnlyList<ActiveCondition> WithBudget(CombatantState combatant, BattleMap map) =>
        WithBudget(combatant.Conditions, combatant.Profile, combatant.IsDefeated ? null : combatant.Position, map);

    /// <inheritdoc cref="WithBudget(CombatantState, BattleMap)"/>
    public static IReadOnlyList<ActiveCondition> WithBudget(
        IReadOnlyList<ActiveCondition> conditions, CombatProfile profile, GridPosition? position, BattleMap map)
    {
        if (profile.Affinities.Count == 0 || position is not { } p || map.LeyAt(p) is not { } cell) return conditions;
        return [.. conditions, .. Conditions(profile.Affinities, WithBonus(cell.Power, profile))];
    }

    /// <summary>Every number in <paramref name="m"/> times <paramref name="power"/> (the die of a periodic effect is kept).</summary>
    public static Modifiers Scale(Modifiers m, int power) => new(
        Accuracy: m.Accuracy * power,
        Dodge: m.Dodge * power,
        AttackKind: m.AttackKind,
        DamageDealt: m.DamageDealt * power,
        DamageTaken: m.DamageTaken is { } t ? new DamageTakenModifier(t.Percent * power, t.Flat * power, t.Tags) : null,
        Movement: m.Movement * power,
        Ap: m.Ap * power,
        Periodic: m.Periodic is { } p ? p with { Bonus = p.Bonus * power } : null);
}
