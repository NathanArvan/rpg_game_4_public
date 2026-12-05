using System.Text.Json;
using RpgGame.Rules;

namespace RpgGame.Api.Maps;

/// <summary>A hand-written map from <c>Maps/*.json</c> (SPRINT_3M M5).</summary>
/// <param name="PartySpawns">Where a GM encounter places players, in order (M7). May be empty.</param>
/// <param name="EnemySpawns">Where a GM encounter places monsters, in order. May be empty.</param>
public sealed record MapDefinition(
    string Id,
    string Name,
    string Description,
    BattleMap Map,
    IReadOnlyList<GridPosition> PartySpawns,
    IReadOnlyList<GridPosition> EnemySpawns);

/// <summary>
/// Loads and validates every map file once (SPRINT_3M M5). A broken map stops startup with a message naming the file (and
/// the row and column for a bad cell), like <see cref="QuickBattle.BattlePresetCatalog"/>. Registered before the preset
/// catalog, which resolves presets' <c>map</c> against it.
/// </summary>
public sealed class MapCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, MapDefinition> _byId;

    public MapCatalog(string directory)
    {
        var maps = Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*.json").Order(StringComparer.Ordinal).Select(Load).ToList()
            : [];
        _byId = new Dictionary<string, MapDefinition>(StringComparer.Ordinal);
        foreach (var map in maps)
            if (!_byId.TryAdd(map.Id, map))
                throw new InvalidDataException($"Two maps use the id '{map.Id}'.");
        All = maps.OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
    }

    public static MapCatalog FromAppDirectory() => new(Path.Combine(AppContext.BaseDirectory, "Maps"));

    /// <summary>Maps by name.</summary>
    public IReadOnlyList<MapDefinition> All { get; }

    public MapDefinition? Find(string? id) => id is null ? null : _byId.GetValueOrDefault(id);

    // ----- Loading & validation -----

    internal static MapDefinition Load(string path)
    {
        var file = Path.GetFileName(path);
        string Fail(string message) => throw new InvalidDataException($"Map {file}: {message}");

        MapDto dto;
        try
        {
            dto = JsonSerializer.Deserialize<MapDto>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidDataException("empty file");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Map {file}: invalid JSON ({ex.Message})", ex);
        }

        if (string.IsNullOrWhiteSpace(dto.Id)) Fail("'id' is required");
        if (string.IsNullOrWhiteSpace(dto.Name)) Fail("'name' is required");
        if (dto.Terrain is null) Fail("'terrain' is required");

        BattleMap map = null!;
        try { map = BattleMap.Parse(dto.Terrain!); }
        catch (FormatException ex) { Fail(ex.Message); }
        if (map.Width < RulesConfig.MinGridSize || map.Width > RulesConfig.MaxGridSize
            || map.Height < RulesConfig.MinGridSize || map.Height > RulesConfig.MaxGridSize)
            Fail($"'terrain' must be between {RulesConfig.MinGridSize} and {RulesConfig.MaxGridSize} cells on each side (it is {map.Width}×{map.Height})");

        var taken = new HashSet<GridPosition>();
        List<GridPosition> Spawns(List<int[]>? cells, string side)
        {
            var list = new List<GridPosition>();
            foreach (var xy in cells ?? [])
            {
                if (xy is not { Length: 2 }) Fail($"'spawns.{side}' cells must be [x, y]");
                var cell = new GridPosition(xy[0], xy[1]);
                if (!map.IsPassable(cell)) Fail($"'spawns.{side}' cell [{cell.X}, {cell.Y}] can't be stood on ({(map.InBounds(cell) ? map.TerrainAt(cell).Name : "off the map")})");
                if (!taken.Add(cell)) Fail($"'spawns' cell [{cell.X}, {cell.Y}] is listed twice");
                list.Add(cell);
            }
            return list;
        }
        var party = Spawns(dto.Spawns?.Party, "party");
        var enemy = Spawns(dto.Spawns?.Enemy, "enemy");
        try { map = map.WithHeights(dto.Heights); } // 3M.4: optional, same size as 'terrain', digits 0–9
        catch (FormatException ex) { Fail(ex.Message); }
        map = map.WithLeyPoints(LeyPointFile.Validate(dto.LeyPoints, map, Fail)); // 3M.5

        return new MapDefinition(dto.Id!.Trim(), dto.Name!.Trim(), dto.Description?.Trim() ?? "", map, party, enemy);
    }

    private sealed class MapDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public List<string>? Terrain { get; set; }
        public List<string>? Heights { get; set; }
        public SpawnsDto? Spawns { get; set; }
        public List<LeyPointFileDto>? LeyPoints { get; set; }
    }

    private sealed class SpawnsDto
    {
        public List<int[]>? Party { get; set; }
        public List<int[]>? Enemy { get; set; }
    }
}
