namespace RpgGame.Rules;

/// <summary>
/// One kind of terrain cell (SPRINT_3M M20). 3M PR 2 has floor and wall; PR 5 fills out the list with costs and flags.
/// Sent to the client on the map so it renders and paths from the server's table.
/// </summary>
/// <param name="MoveCost">Movement points to step in; null when <paramref name="BlocksMovement"/>.</param>
public sealed record TerrainType(char Code, string Name, int? MoveCost, bool BlocksMovement, bool BlocksSight)
{
    public static readonly TerrainType Floor = new(BattleMap.Floor, "Floor", 1, false, false);
    public static readonly TerrainType Wall = new(BattleMap.Wall, "Wall", null, true, true);

    /// <summary>Every terrain a map may use.</summary>
    public static IReadOnlyList<TerrainType> All { get; } = [Floor, Wall];
}

/// <summary>
/// The battlefield (SPRINT_3M M5, M6): its size and a terrain grid, one row string per y, one character per cell.
/// Immutable, and copied into the encounter when it starts, so retuning a map file never changes a running fight.
/// In 3M PR 2 the only terrain is <see cref="Floor"/> (<c>.</c>) and <see cref="Wall"/> (<c>#</c>): a wall fills its
/// whole cell and blocks movement and line of sight (<see cref="LineOfSight"/>).
/// </summary>
public sealed class BattleMap : IEquatable<BattleMap>
{
    public const char Floor = '.';
    public const char Wall = '#';

    private readonly bool[] _walls;
    private readonly Dictionary<GridPosition, LeyCell> _ley;

    private BattleMap(int width, int height, IReadOnlyList<string> terrain, bool[] walls,
        IReadOnlyList<LeyPoint>? leyPoints = null, IReadOnlyList<LeyPointSpec>? leySpecs = null)
    {
        Width = width;
        Height = height;
        Terrain = terrain;
        _walls = walls;
        LeyPoints = leyPoints ?? [];
        LeySpecs = leySpecs ?? [];
        _ley = LeyField.Compile(LeyPoints);
    }

    /// <summary>The map's ley points (SPRINT_3M M15), cells expanded, in the order the map lists them.</summary>
    public IReadOnlyList<LeyPoint> LeyPoints { get; }

    /// <summary>The ley points as authored (shapes), the source of truth the Api stores and sends.</summary>
    public IReadOnlyList<LeyPointSpec> LeySpecs { get; }

    /// <summary>
    /// The same map with these ley points (SPRINT_3M M15), expanded on its floor cells and compiled per cell with the
    /// overlap rules (<see cref="LeyField.Compile"/>). Replaces any ley points it had.
    /// </summary>
    public BattleMap WithLeyPoints(IReadOnlyList<LeyPointSpec> specs)
    {
        ArgumentNullException.ThrowIfNull(specs);
        var points = specs.Select(s => LeyPoint.FromSpec(s, this)).ToList();
        return new BattleMap(Width, Height, Terrain, _walls, points, specs.ToList());
    }

    /// <summary>What ley energy surfaces at <paramref name="p"/> (power and aspects after overlaps), or null for none.</summary>
    public LeyCell? LeyAt(GridPosition p) => _ley.GetValueOrDefault(p);

    /// <summary>Whether any cell carries ley energy.</summary>
    public bool HasLey => _ley.Count > 0;

    public int Width { get; }
    public int Height { get; }

    /// <summary>The terrain rows, top (y = 0) first.</summary>
    public IReadOnlyList<string> Terrain { get; }

    /// <summary>A map with no walls.</summary>
    public static BattleMap Open(int width, int height)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), $"A map needs a positive size, not {width}×{height}.");
        var row = new string(Floor, width);
        return new BattleMap(width, height, Enumerable.Repeat(row, height).ToList(), new bool[width * height]);
    }

    /// <summary>
    /// Builds a map from its terrain rows. Throws <see cref="FormatException"/> naming the row and column (from 0) when
    /// the rows are empty, of different lengths, or hold a character that isn't terrain.
    /// </summary>
    public static BattleMap Parse(IReadOnlyList<string> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0 || rows[0].Length == 0)
            throw new FormatException("'terrain' must have at least one non-empty row.");
        int width = rows[0].Length, height = rows.Count;
        var walls = new bool[width * height];
        for (int y = 0; y < height; y++)
        {
            if (rows[y].Length != width)
                throw new FormatException($"'terrain' row {y} is {rows[y].Length} cells long; row 0 is {width}.");
            for (int x = 0; x < width; x++)
            {
                switch (rows[y][x])
                {
                    case Floor: break;
                    case Wall: walls[y * width + x] = true; break;
                    default:
                        throw new FormatException($"'terrain' row {y}, column {x}: unknown terrain '{rows[y][x]}' (use '.' or '#').");
                }
            }
        }
        return new BattleMap(width, height, rows.ToList(), walls);
    }

    public bool InBounds(GridPosition p) => p.X >= 0 && p.Y >= 0 && p.X < Width && p.Y < Height;

    /// <summary>A wall cell. Off the map counts as a wall.</summary>
    public bool IsWall(GridPosition p) => !InBounds(p) || _walls[p.Y * Width + p.X];

    /// <summary>A cell something can stand on: on the map and not a wall.</summary>
    public bool IsPassable(GridPosition p) => InBounds(p) && !_walls[p.Y * Width + p.X];

    /// <summary>
    /// A cell that blocks line of sight (SPRINT_3M M13): a wall (off the map counts as one). Blocks-sight terrain
    /// (PR 5) and higher ground (PR 6) join it later.
    /// </summary>
    public bool BlocksSight(GridPosition p) => IsWall(p);

    /// <summary>Whether the map has any walls (a blank map behaves exactly like the old open grid).</summary>
    public bool HasWalls => _walls.Any(w => w);

    public bool Equals(BattleMap? other) =>
        other is not null && Width == other.Width && Height == other.Height && Terrain.SequenceEqual(other.Terrain)
        && LeySpecs.SequenceEqual(other.LeySpecs);

    public override bool Equals(object? obj) => Equals(obj as BattleMap);

    public override int GetHashCode() => HashCode.Combine(Width, Height);

    public override string ToString() => $"{Width}×{Height} map";
}
