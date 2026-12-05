using RpgGame.Rules;

namespace RpgGame.Api.Services;

/// <summary>Where a GM encounter puts each side when it starts (SPRINT_3M M7).</summary>
internal static class SpawnPlacement
{
    /// <summary>
    /// <paramref name="count"/> distinct floor cells for one side, added to <paramref name="taken"/>: the map's spawn cells
    /// in order, then the free floor cells nearest the last spawn cell (Chebyshev distance, then top-to-bottom,
    /// left-to-right). With no spawn cells, the free floor cells along <paramref name="row"/> from its left end, then the rows
    /// next to it (on a blank map: (0, row), (1, row), …, as before 3M.2). If the map is full, cells are reused.
    /// </summary>
    public static List<GridPosition> Place(BattleMap map, IReadOnlyList<GridPosition> spawns, int count, int row, HashSet<GridPosition> taken)
    {
        var cells = new List<GridPosition>(count);
        foreach (var spawn in spawns)
        {
            if (cells.Count == count) break;
            if (taken.Add(spawn)) cells.Add(spawn);
        }
        if (cells.Count == count) return cells;

        var anchor = spawns.Count > 0 ? spawns[^1] : new GridPosition(0, row);
        var free = Enumerable.Range(0, map.Width * map.Height)
            .Select(i => new GridPosition(i % map.Width, i / map.Width))
            .Where(c => map.IsPassable(c) && !taken.Contains(c));
        var ordered = spawns.Count > 0
            ? free.OrderBy(c => c.ChebyshevDistanceTo(anchor)).ThenBy(c => c.Y).ThenBy(c => c.X)
            : free.OrderBy(c => Math.Abs(c.Y - row)).ThenBy(c => c.Y).ThenBy(c => c.X);
        foreach (var cell in ordered)
        {
            if (cells.Count == count) break;
            taken.Add(cell);
            cells.Add(cell);
        }
        // A full map: stack on the anchor rather than fail (the resolver tolerates it, PR 0).
        while (cells.Count < count) cells.Add(anchor);
        return cells;
    }
}
