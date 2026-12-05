namespace RpgGame.Rules;

/// <summary>
/// Line of sight (SPRINT_3M M13): a straight segment from the centre of one cell to the centre of another, blocked by
/// any cell that <see cref="BattleMap.BlocksSight"/>, or that is taller than both ends (SPRINT_3M M21 #10), whose interior
/// it passes through. The two end cells never block.
/// Where the segment passes exactly through a grid corner, the two cells that only touch that corner block only if
/// both of them do: you can see diagonally past one wall corner, not between two walls that meet at a corner.
/// </summary>
/// <remarks>
/// <para>Symmetric by construction (if A sees B, B sees A) and computed with integers only, in doubled coordinates
/// (a cell <c>(x, y)</c> spans <c>[2x, 2x + 2]</c> and its centre is <c>(2x + 1, 2y + 1)</c>), so the client's twin
/// (<c>client/src/app/rules/line-of-sight.ts</c>) can't disagree on rounding. Both run
/// <c>contracts/line-of-sight-cases.json</c>.</para>
/// <para>Combatants never block sight (no soft cover until 3D.2). Ranges stay Chebyshev: a wall doesn't make a target
/// further away, it hides it.</para>
/// </remarks>
public static class LineOfSight
{
    /// <summary>Whether <paramref name="a"/> and <paramref name="b"/> can see each other on <paramref name="map"/>.</summary>
    public static bool Clear(BattleMap map, GridPosition a, GridPosition b)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (a == b || (!map.HasSightBlockers && !map.HasHeights)) return true;
        // Higher ground (SPRINT_3M M21 #10): a cell taller than both ends blocks, like a wall. Symmetric in a and b.
        int eye = Math.Max(map.HeightAt(a), map.HeightAt(b));
        bool Blocks(GridPosition p) => map.BlocksSight(p) || map.HeightAt(p) > eye;

        // Doubled coordinates: centres are odd, grid lines even.
        long ax = 2L * a.X + 1, ay = 2L * a.Y + 1;
        long dx = 2L * (b.X - a.X), dy = 2L * (b.Y - a.Y);
        // Which side of the line a doubled point is on: 0 on it, the sign tells the side.
        long Side(long px, long py) => dx * (py - ay) - dy * (px - ax);

        int minX = Math.Min(a.X, b.X), maxX = Math.Max(a.X, b.X);
        int minY = Math.Min(a.Y, b.Y), maxY = Math.Max(a.Y, b.Y);

        // Cells whose interior the line passes through: some corner strictly on each side. Within the segment's
        // bounding box that is exactly the cells the segment itself crosses (the ends are centres).
        for (int y = minY; y <= maxY; y++)
        {
            for (int x = minX; x <= maxX; x++)
            {
                if ((x == a.X && y == a.Y) || (x == b.X && y == b.Y)) continue;
                if (!Blocks(new GridPosition(x, y))) continue;
                long s1 = Side(2L * x, 2L * y), s2 = Side(2L * x + 2, 2L * y);
                long s3 = Side(2L * x, 2L * y + 2), s4 = Side(2L * x + 2, 2L * y + 2);
                long lo = Math.Min(Math.Min(s1, s2), Math.Min(s3, s4));
                long hi = Math.Max(Math.Max(s1, s2), Math.Max(s3, s4));
                if (lo < 0 && hi > 0) return false;
            }
        }

        // Grid corners the segment passes exactly through (strictly between its ends): the two side cells there,
        // which the line only touches, block only together. Only diagonal-ish lines pass through corners.
        if (dx == 0 || dy == 0) return true;
        bool sameSign = (dx > 0) == (dy > 0);
        for (int py = minY + 1; py <= maxY; py++)
        {
            for (int px = minX + 1; px <= maxX; px++)
            {
                if (Side(2L * px, 2L * py) != 0) continue;
                // Going down-right (or up-left) the line runs through (px-1, py-1) and (px, py); the side cells are
                // the other two. Otherwise the reverse.
                var (s1, s2) = sameSign
                    ? (new GridPosition(px, py - 1), new GridPosition(px - 1, py))
                    : (new GridPosition(px - 1, py - 1), new GridPosition(px, py));
                if (Blocks(s1) && Blocks(s2)) return false;
            }
        }
        return true;
    }
}
