namespace RpgGame.Rules;

/// <summary>
/// One kind of terrain cell (SPRINT_3M M20): a fixed list in code (<see cref="All"/>, also
/// <see cref="RulesConfig.Terrain"/>), sent to the client on the map so it renders and paths from the server's table.
/// Stepping into a cell costs its <see cref="MoveCost"/> (the same for diagonal and cardinal steps); a
/// <see cref="BlocksMovement"/> cell can't be entered or cut past diagonally; a <see cref="BlocksSight"/> cell blocks
/// line of sight like a wall.
/// </summary>
/// <param name="MoveCost">Movement points to step in; null when <paramref name="BlocksMovement"/>.</param>
public sealed record TerrainType(char Code, string Name, int? MoveCost, bool BlocksMovement, bool BlocksSight)
{
    public static readonly TerrainType Floor = new(BattleMap.Floor, "Floor", 1, false, false);
    public static readonly TerrainType Wall = new(BattleMap.Wall, "Wall", null, true, true);
    public static readonly TerrainType Rough = new(',', "Rough ground", 2, false, false);
    public static readonly TerrainType ShallowWater = new('~', "Shallow water", 2, false, false);
    public static readonly TerrainType Thicket = new('T', "Thicket", 2, false, true);
    public static readonly TerrainType DeepWater = new('=', "Deep water", null, true, false);
    public static readonly TerrainType Chasm = new('x', "Chasm", null, true, false);

    /// <summary>Every terrain a map may use, in the order the client's legend lists them.</summary>
    public static IReadOnlyList<TerrainType> All { get; } = [Floor, Wall, Rough, ShallowWater, Thicket, DeepWater, Chasm];

    /// <summary>The terrain for a map character, or null if it isn't one.</summary>
    public static TerrainType? ForCode(char code)
    {
        foreach (var t in All) if (t.Code == code) return t;
        return null;
    }
}

/// <summary>
/// The battlefield (SPRINT_3M M5, M6): its size and a terrain grid, one row string per y, one character per cell.
/// Immutable, and copied into the encounter when it starts, so retuning a map file never changes a running fight.
/// Each character is a <see cref="TerrainType"/> code (SPRINT_3M M20): <see cref="Floor"/> (<c>.</c>), <see cref="Wall"/>
/// (<c>#</c>: fills its whole cell, blocks movement and line of sight), and from 3M PR 5 rough ground, water, thicket and
/// chasm, which cost more to cross or block movement or sight.
/// </summary>
public sealed class BattleMap : IEquatable<BattleMap>
{
    public const char Floor = '.';
    public const char Wall = '#';

    /// <summary>The highest height level a map may use (ELEVATION.md §3: one digit per cell).</summary>
    public const int MaxHeight = 9;

    private readonly TerrainType[] _cells;
    private readonly byte[]? _heights;
    private readonly Dictionary<GridPosition, LeyCell> _ley;

    private BattleMap(int width, int height, IReadOnlyList<string> terrain, TerrainType[] cells,
        IReadOnlyList<LeyPoint>? leyPoints = null, IReadOnlyList<LeyPointSpec>? leySpecs = null,
        IReadOnlyList<string>? heightRows = null, byte[]? heights = null)
    {
        Width = width;
        Height = height;
        Terrain = terrain;
        _cells = cells;
        _heights = heights;
        Heights = heightRows;
        LeyPoints = leyPoints ?? [];
        LeySpecs = leySpecs ?? [];
        _ley = LeyField.Compile(LeyPoints);
    }

    /// <summary>
    /// The height rows as authored (SPRINT_3M M21, ELEVATION.md §8: one digit 0–9 per cell, top row first), or null for a
    /// flat map (every cell at 0).
    /// </summary>
    public IReadOnlyList<string>? Heights { get; }

    /// <summary>Whether any cell is above 0 (a map without heights is flat: no slopes, cliffs or high ground).</summary>
    public bool HasHeights => _heights is not null;

    /// <summary>
    /// The height level of <paramref name="p"/> (0–9; ELEVATION.md §3). A combatant stands on its cell, so this is its
    /// height too. Off the map counts as 0 (it's a wall anyway).
    /// </summary>
    public int HeightAt(GridPosition p) => _heights is not null && InBounds(p) ? _heights[p.Y * Width + p.X] : 0;

    /// <summary>
    /// The same map with these height rows (SPRINT_3M M21): the same size as the terrain, one digit 0–9 per cell. Null, or
    /// rows that are all 0, make it flat. Throws <see cref="FormatException"/> naming the row and column (from 0) when the
    /// rows don't match the terrain's size or hold a character that isn't a digit.
    /// </summary>
    public BattleMap WithHeights(IReadOnlyList<string>? rows)
    {
        if (rows is null) return new BattleMap(Width, Height, Terrain, _cells, LeyPoints, LeySpecs);
        if (rows.Count != Height)
            throw new FormatException($"'heights' has {rows.Count} rows; 'terrain' has {Height}.");
        var heights = new byte[Width * Height];
        bool any = false;
        for (int y = 0; y < Height; y++)
        {
            if (rows[y].Length != Width)
                throw new FormatException($"'heights' row {y} is {rows[y].Length} cells long; 'terrain' rows are {Width}.");
            for (int x = 0; x < Width; x++)
            {
                char c = rows[y][x];
                if (c < '0' || c > '0' + MaxHeight)
                    throw new FormatException($"'heights' row {y}, column {x}: '{c}' isn't a height (use a digit 0–{MaxHeight}).");
                heights[y * Width + x] = (byte)(c - '0');
                any |= c != '0';
            }
        }
        return any
            ? new BattleMap(Width, Height, Terrain, _cells, LeyPoints, LeySpecs, rows.ToList(), heights)
            : new BattleMap(Width, Height, Terrain, _cells, LeyPoints, LeySpecs);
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
        return new BattleMap(Width, Height, Terrain, _cells, points, specs.ToList(), Heights, _heights);
    }

    /// <summary>What ley energy surfaces at <paramref name="p"/> (power and aspects after overlaps), or null for none.</summary>
    public LeyCell? LeyAt(GridPosition p) => _ley.GetValueOrDefault(p);

    /// <summary>Whether any cell carries ley energy.</summary>
    public bool HasLey => _ley.Count > 0;

    public int Width { get; }
    public int Height { get; }

    /// <summary>The terrain rows, top (y = 0) first.</summary>
    public IReadOnlyList<string> Terrain { get; }

    /// <summary>A map with no walls: every cell floor.</summary>
    public static BattleMap Open(int width, int height)
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), $"A map needs a positive size, not {width}×{height}.");
        var row = new string(Floor, width);
        var cells = new TerrainType[width * height];
        Array.Fill(cells, TerrainType.Floor);
        return new BattleMap(width, height, Enumerable.Repeat(row, height).ToList(), cells);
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
        var cells = new TerrainType[width * height];
        for (int y = 0; y < height; y++)
        {
            if (rows[y].Length != width)
                throw new FormatException($"'terrain' row {y} is {rows[y].Length} cells long; row 0 is {width}.");
            for (int x = 0; x < width; x++)
            {
                cells[y * width + x] = TerrainType.ForCode(rows[y][x])
                    ?? throw new FormatException(
                        $"'terrain' row {y}, column {x}: unknown terrain '{rows[y][x]}' (use one of {Codes}).");
            }
        }
        return new BattleMap(width, height, rows.ToList(), cells);
    }

    private static string Codes => string.Join(" ", TerrainType.All.Select(t => $"'{t.Code}'"));

    public bool InBounds(GridPosition p) => p.X >= 0 && p.Y >= 0 && p.X < Width && p.Y < Height;

    /// <summary>The terrain at <paramref name="p"/>; off the map counts as a wall.</summary>
    public TerrainType TerrainAt(GridPosition p) => InBounds(p) ? _cells[p.Y * Width + p.X] : TerrainType.Wall;

    /// <summary>A wall cell. Off the map counts as a wall.</summary>
    public bool IsWall(GridPosition p) => TerrainAt(p) == TerrainType.Wall;

    /// <summary>A cell that can't be entered (SPRINT_3M M20): walls, deep water, chasms; off the map counts.</summary>
    public bool BlocksMovement(GridPosition p) => TerrainAt(p).BlocksMovement;

    /// <summary>A cell on the map's edge: where a combatant can Escape from (SPRINT_H2_2 E2).</summary>
    public bool IsEdge(GridPosition p) =>
        InBounds(p) && (p.X == 0 || p.Y == 0 || p.X == Width - 1 || p.Y == Height - 1);

    /// <summary>A cell something can stand on: on the map and not blocking movement.</summary>
    public bool IsPassable(GridPosition p) => !BlocksMovement(p);

    /// <summary>Movement points to step into <paramref name="p"/> (M20), or null if it can't be entered.</summary>
    public int? MoveCost(GridPosition p) => TerrainAt(p).MoveCost;

    /// <summary>
    /// A cell whose terrain blocks line of sight (SPRINT_3M M13, M20): walls and thickets (off the map counts as a wall).
    /// Higher ground blocks too, but only depending on who looks (<see cref="LineOfSight"/>, M21 #10).
    /// </summary>
    public bool BlocksSight(GridPosition p) => TerrainAt(p).BlocksSight;

    /// <summary>Whether the map has any walls.</summary>
    public bool HasWalls => _cells.Any(c => c == TerrainType.Wall);

    /// <summary>Whether any cell blocks sight (a map without one: everyone sees everyone).</summary>
    public bool HasSightBlockers => _cells.Any(c => c.BlocksSight);

    /// <summary>
    /// Every cell plain floor at one height: paths are the old straight lines and cost their length (a blank map behaves
    /// exactly like the old open grid).
    /// </summary>
    public bool IsPlain => !HasHeights && _cells.All(c => c == TerrainType.Floor);

    public bool Equals(BattleMap? other) =>
        other is not null && Width == other.Width && Height == other.Height && Terrain.SequenceEqual(other.Terrain)
        && LeySpecs.SequenceEqual(other.LeySpecs)
        && (Heights ?? []).SequenceEqual(other.Heights ?? []);

    public override bool Equals(object? obj) => Equals(obj as BattleMap);

    public override int GetHashCode() => HashCode.Combine(Width, Height);

    public override string ToString() => $"{Width}×{Height} map";
}
