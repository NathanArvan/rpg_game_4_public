namespace RpgGame.Rules;

/// <summary>
/// Combatants a path has to respect (SPRINT_3M M8), from the mover's point of view: <see cref="Blocked"/> cells (standing
/// enemies) can't be entered or cut past diagonally, like walls; <see cref="NoEnd"/> cells (allies and bodies) can be
/// passed through but aren't picked as the end of a detour (B1, B2); <see cref="Bodies"/> (Downed, Stable or Dead, any
/// side; a subset of <see cref="NoEnd"/>) cost <see cref="RulesConfig.BodyMoveCost"/> extra to step into (M20).
/// </summary>
public sealed record PathObstacles(
    IReadOnlySet<GridPosition> Blocked, IReadOnlySet<GridPosition> NoEnd, IReadOnlySet<GridPosition>? Bodies = null)
{
    // Declared before None: static initializers run in order, and None's constructor reads it.
    private static readonly IReadOnlySet<GridPosition> Empty = new HashSet<GridPosition>();

    public static readonly PathObstacles None = new(new HashSet<GridPosition>(), new HashSet<GridPosition>());

    /// <summary>Cells holding a body: passable at <see cref="RulesConfig.BodyMoveCost"/> extra, never a move's end.</summary>
    public IReadOnlySet<GridPosition> Bodies { get; init; } = Bodies ?? Empty;

    /// <summary>
    /// The obstacles <paramref name="mover"/> sees: a standing enemy on the map is <see cref="Blocked"/>; a standing ally
    /// is <see cref="NoEnd"/>; a combatant out of the fight (a body, any side) is one of the <see cref="Bodies"/> and
    /// <see cref="NoEnd"/> (3M PR 5: passable at a cost). Who is an ally is decided by <see cref="Relations.Between"/>.
    /// </summary>
    public static PathObstacles For(
        CombatantState mover, IEnumerable<(CombatantState Combatant, GridPosition Cell, bool IsOut)> others)
    {
        var blocked = new HashSet<GridPosition>();
        var noEnd = new HashSet<GridPosition>();
        var bodies = new HashSet<GridPosition>();
        foreach (var (c, cell, isOut) in others)
        {
            if (c.Id == mover.Id) continue;
            if (isOut) bodies.Add(cell);
            else if (Relations.Between(mover, c) == Relation.Ally) noEnd.Add(cell);
            else blocked.Add(cell);
        }
        noEnd.UnionWith(bodies);
        noEnd.ExceptWith(blocked);
        bodies.ExceptWith(blocked);
        return new PathObstacles(blocked, noEnd, bodies);
    }
}

/// <summary>
/// The shared pathfinder (SPRINT_3M M8–M12): 8-direction steps, shortest by cost, no corner cutting, deterministic ties.
/// Used by the resolver, <see cref="PlanValidator"/> and <see cref="EnemyAi"/>; the client's
/// <c>client/src/app/rules/pathfinder.ts</c> is a line-for-line port, and both run <c>contracts/pathfinding-cases.json</c>.
/// </summary>
/// <remarks>
/// <para><b>Steps</b> (<see cref="CanStep"/>): to any of the 8 neighbours that is on the map, not a wall and not a
/// <see cref="PathObstacles.Blocked"/> cell. A diagonal step also needs both orthogonal cells it passes between to be
/// enterable the same way (no corner cutting, M8).</para>
/// <para><b>Cost</b> (<see cref="StepCost"/>): the entered cell's terrain cost (M20: floor 1, rough ground / water /
/// thicket 2), plus <see cref="RulesConfig.BodyMoveCost"/> on a cell with a body, plus <see cref="RulesConfig.SlopeUpCost"/>
/// going up a slope (M21); cliffs (2+ levels) can't be crossed or cut past.</para>
/// <para><b>Ties</b> (M9): Dijkstra runs from the target (a distance-to-target field); the walk from the start takes, among
/// the neighbours still on a cheapest path, the straight-line step <c>(sign dx, sign dy)</c> first, then the two steps
/// that keep one axis of it, then the rest, each group clockwise from north. On an open map with nobody in the way that
/// is exactly the old Chebyshev path (diagonal while both axes differ, then straight).</para>
/// </remarks>
public static class Pathfinder
{
    /// <summary>The 8 directions clockwise from north (north is y − 1).</summary>
    private static readonly (int Dx, int Dy)[] Clockwise =
        [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)];

    /// <summary>
    /// The cost of stepping from <paramref name="a"/> to its neighbour <paramref name="b"/> (SPRINT_3M M20): the terrain
    /// cost of the cell stepped into (the same for diagonal and cardinal steps), plus <see cref="RulesConfig.BodyMoveCost"/>
    /// if a body lies there, plus <see cref="RulesConfig.SlopeUpCost"/> going one level up (M21). Only meaningful for a
    /// step <see cref="CanStep"/> allows.
    /// </summary>
    public static int StepCost(BattleMap map, GridPosition a, GridPosition b, PathObstacles? obstacles = null) =>
        (map.MoveCost(b) ?? 0)
        + (obstacles is not null && obstacles.Bodies.Contains(b) ? RulesConfig.BodyMoveCost : 0)
        + (map.HeightAt(b) - map.HeightAt(a) == 1 ? RulesConfig.SlopeUpCost : 0); // up a slope (M21 #3)

    /// <summary>The total step cost of walking <paramref name="path"/> (its first cell is where the walk starts).</summary>
    public static int CostOf(BattleMap map, IReadOnlyList<GridPosition> path, PathObstacles? obstacles = null)
    {
        int cost = 0;
        for (int i = 1; i < path.Count; i++) cost += StepCost(map, path[i - 1], path[i], obstacles);
        return cost;
    }

    /// <summary>
    /// Whether a single step from <paramref name="a"/> to the neighbouring <paramref name="b"/> is legal: <paramref name="b"/>
    /// is enterable and not a cliff away (M21 #5); a diagonal step also needs both orthogonal cells it passes between to be
    /// steppable from <paramref name="a"/> the same way (no corner cutting past walls, blockers or cliffs, ELEVATION.md §4.1).
    /// </summary>
    public static bool CanStep(BattleMap map, GridPosition a, GridPosition b, PathObstacles? obstacles = null)
    {
        int dx = b.X - a.X, dy = b.Y - a.Y;
        if ((dx == 0 && dy == 0) || Math.Abs(dx) > 1 || Math.Abs(dy) > 1) return false;
        obstacles ??= PathObstacles.None;
        if (!Steppable(map, a, b, obstacles)) return false;
        if (dx != 0 && dy != 0
            && (!Steppable(map, a, new GridPosition(a.X + dx, a.Y), obstacles)
                || !Steppable(map, a, new GridPosition(a.X, a.Y + dy), obstacles)))
            return false;
        return true;
    }

    private static bool Steppable(BattleMap map, GridPosition from, GridPosition to, PathObstacles obstacles) =>
        Enterable(map, to, obstacles) && Elevation.Edge(map, from, to) != EdgeKind.Cliff;

    private static bool Enterable(BattleMap map, GridPosition p, PathObstacles obstacles) =>
        map.IsPassable(p) && !obstacles.Blocked.Contains(p);

    /// <summary>
    /// The cheapest path from <paramref name="from"/> to <paramref name="to"/>, both included, or null when there is
    /// none (the target is off the map, a wall, blocked, or walled off). <c>[from]</c> when they're the same cell.
    /// </summary>
    public static List<GridPosition>? Path(BattleMap map, GridPosition from, GridPosition to, PathObstacles? obstacles = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        obstacles ??= PathObstacles.None;
        if (from == to) return [from];
        if (!Enterable(map, to, obstacles)) return null;
        var dist = DistancesTo(map, to, from, obstacles);
        if (dist[Index(map, from)] < 0) return null;
        return Walk(map, from, to, dist, obstacles);
    }

    /// <summary>The cost of <see cref="Path"/>, or null when there is no path.</summary>
    public static int? Cost(BattleMap map, GridPosition from, GridPosition to, PathObstacles? obstacles = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        obstacles ??= PathObstacles.None;
        if (from == to) return 0;
        if (!Enterable(map, to, obstacles)) return null;
        var d = DistancesTo(map, to, from, obstacles)[Index(map, from)];
        return d < 0 ? null : d;
    }

    /// <summary>
    /// A path toward <paramref name="to"/> even when combatants wall it off (M8): the path to it if there is one, else
    /// the path to the reachable cell closest to it: by Chebyshev distance to the target, then path cost, then the cell
    /// most in line with the target (smallest |dx| + |dy|), then top-to-bottom, left-to-right. Never ends a detour on a
    /// <see cref="PathObstacles.NoEnd"/> cell. <c>[from]</c> if nothing gets closer than standing still.
    /// </summary>
    public static List<GridPosition> PathToward(BattleMap map, GridPosition from, GridPosition to, PathObstacles? obstacles = null)
    {
        obstacles ??= PathObstacles.None;
        if (Path(map, from, to, obstacles) is { } direct) return direct;

        var dist = DistancesFrom(map, from, obstacles, int.MaxValue);
        var best = from;
        (int, int, int, int, int) bestKey = (from.ChebyshevDistanceTo(to), 0, Manhattan(from, to), from.Y, from.X);
        for (int i = 0; i < dist.Length; i++)
        {
            if (dist[i] < 0) continue;
            var cell = new GridPosition(i % map.Width, i / map.Width);
            if (cell == from || obstacles.NoEnd.Contains(cell)) continue;
            var key = (cell.ChebyshevDistanceTo(to), dist[i], Manhattan(cell, to), cell.Y, cell.X);
            if (key.CompareTo(bestKey) < 0) (best, bestKey) = (cell, key);
        }
        return best == from ? [from] : Path(map, from, best, obstacles)!;
    }

    /// <summary>
    /// Every cell reachable from <paramref name="from"/> for at most <paramref name="budget"/>, with its cost
    /// (<paramref name="from"/> itself at 0). <see cref="PathObstacles.NoEnd"/> cells are included: callers that
    /// want only places to end a move skip them.
    /// </summary>
    public static Dictionary<GridPosition, int> Reachable(BattleMap map, GridPosition from, int budget, PathObstacles? obstacles = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        var dist = DistancesFrom(map, from, obstacles ?? PathObstacles.None, Math.Max(0, budget));
        var result = new Dictionary<GridPosition, int>();
        for (int i = 0; i < dist.Length; i++)
            if (dist[i] >= 0) result[new GridPosition(i % map.Width, i / map.Width)] = dist[i];
        if (!map.InBounds(from)) result[from] = 0;
        return result;
    }

    /// <summary>
    /// Path cost from every cell to <paramref name="target"/> (−1 where it can't be reached), ignoring obstacles other
    /// than the map's: what the AI uses for "nearest" and "closer to the target".
    /// </summary>
    public static int[] DistanceField(BattleMap map, GridPosition target, PathObstacles? obstacles = null) =>
        DistancesTo(map, target, stopAt: null, obstacles ?? PathObstacles.None);

    /// <summary>Reads a cell of a <see cref="DistanceField"/>: its cost, or null if unreachable or off the map.</summary>
    public static int? FieldAt(BattleMap map, int[] field, GridPosition p)
    {
        if (!map.InBounds(p)) return null;
        var d = field[Index(map, p)];
        return d < 0 ? null : d;
    }

    // ----- Internals -----

    private static int Index(BattleMap map, GridPosition p) => p.Y * map.Width + p.X;

    private static int Manhattan(GridPosition a, GridPosition b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    /// <summary>
    /// Dijkstra from <paramref name="target"/> backwards: cost of the cheapest path from each cell to it (−1 = none).
    /// <paramref name="stopAt"/> may itself be unenterable (a mover's own cell): it gets a distance but isn't expanded,
    /// and the search stops once it's settled.
    /// </summary>
    private static int[] DistancesTo(BattleMap map, GridPosition target, GridPosition? stopAt, PathObstacles obstacles)
    {
        var dist = new int[map.Width * map.Height];
        Array.Fill(dist, -1);
        if (!map.InBounds(target)) return dist;
        if (stopAt is { } s && !map.InBounds(s)) stopAt = null;

        var queue = new PriorityQueue<GridPosition, int>();
        dist[Index(map, target)] = 0;
        queue.Enqueue(target, 0);
        while (queue.TryDequeue(out var u, out var du))
        {
            if (du != dist[Index(map, u)]) continue; // stale
            if (u == stopAt) break;
            if (u != target && !Enterable(map, u, obstacles)) continue; // only the stop cell can be unenterable
            foreach (var (dx, dy) in Clockwise)
            {
                var v = new GridPosition(u.X - dx, u.Y - dy); // a cell that steps (dx, dy) onto u
                if (!map.InBounds(v)) continue;
                if (v != stopAt && !Enterable(map, v, obstacles)) continue;
                if (!CanStep(map, v, u, obstacles)) continue;
                int nd = du + StepCost(map, v, u, obstacles);
                int vi = Index(map, v);
                if (dist[vi] >= 0 && dist[vi] <= nd) continue;
                dist[vi] = nd;
                queue.Enqueue(v, nd);
            }
        }
        return dist;
    }

    /// <summary>Dijkstra from <paramref name="from"/>: cost of the cheapest path to each cell (−1 = none or over budget).</summary>
    private static int[] DistancesFrom(BattleMap map, GridPosition from, PathObstacles obstacles, int budget)
    {
        var dist = new int[map.Width * map.Height];
        Array.Fill(dist, -1);
        if (!map.InBounds(from)) return dist;

        var queue = new PriorityQueue<GridPosition, int>();
        dist[Index(map, from)] = 0;
        queue.Enqueue(from, 0);
        while (queue.TryDequeue(out var u, out var du))
        {
            if (du != dist[Index(map, u)]) continue;
            foreach (var (dx, dy) in Clockwise)
            {
                var v = new GridPosition(u.X + dx, u.Y + dy);
                if (!CanStep(map, u, v, obstacles)) continue;
                int nd = du + StepCost(map, u, v, obstacles);
                if (nd > budget) continue;
                int vi = Index(map, v);
                if (dist[vi] >= 0 && dist[vi] <= nd) continue;
                dist[vi] = nd;
                queue.Enqueue(v, nd);
            }
        }
        return dist;
    }

    /// <summary>Walks a distance-to-target field from <paramref name="from"/>, breaking ties by the M9 preference.</summary>
    private static List<GridPosition> Walk(BattleMap map, GridPosition from, GridPosition to, int[] dist, PathObstacles obstacles)
    {
        var path = new List<GridPosition> { from };
        var here = from;
        while (here != to)
        {
            int dHere = dist[Index(map, here)];
            GridPosition? next = null;
            foreach (var (dx, dy) in Preference(here, to))
            {
                var n = new GridPosition(here.X + dx, here.Y + dy);
                if (!CanStep(map, here, n, obstacles)) continue;
                int dn = dist[Index(map, n)];
                if (dn >= 0 && dn + StepCost(map, here, n, obstacles) == dHere) { next = n; break; }
            }
            // Can't happen with a consistent field; guard against looping forever.
            if (next is not { } step) throw new InvalidOperationException($"Pathfinder lost the way at {here} toward {to}.");
            here = step;
            path.Add(here);
        }
        return path;
    }

    /// <summary>
    /// The M9 order of the 8 directions from <paramref name="here"/> toward <paramref name="to"/>: the straight-line step,
    /// then the two that keep one of its axes, then the rest; within each group, clockwise from north.
    /// </summary>
    internal static IEnumerable<(int Dx, int Dy)> Preference(GridPosition here, GridPosition to)
    {
        var straight = (Math.Sign(to.X - here.X), Math.Sign(to.Y - here.Y));
        yield return straight;
        foreach (var d in Clockwise)
            if (d != straight && KeepsAxis(d, straight)) yield return d;
        foreach (var d in Clockwise)
            if (d != straight && !KeepsAxis(d, straight)) yield return d;
    }

    /// <summary>
    /// For a diagonal straight step, the two cardinal steps along its axes; for a cardinal one, the two diagonals that keep
    /// its direction.
    /// </summary>
    private static bool KeepsAxis((int Dx, int Dy) d, (int Dx, int Dy) straight)
    {
        if (straight.Dx != 0 && straight.Dy != 0)
            return (d.Dx == straight.Dx && d.Dy == 0) || (d.Dx == 0 && d.Dy == straight.Dy);
        if (straight.Dx != 0) return d.Dx == straight.Dx && d.Dy != 0;
        if (straight.Dy != 0) return d.Dy == straight.Dy && d.Dx != 0;
        return false;
    }
}
