using RpgGame.Api.Classes;
using RpgGame.Api.CombatProfiles;
using RpgGame.Api.Maps;
using RpgGame.Api.Progression;
using RpgGame.Rules;
using RpgGame.Domain.Entities;
using System.Text.Json;

namespace RpgGame.Api.QuickBattle;

/// <summary>
/// Loads and validates every battle preset once. A broken preset file stops startup with a message
/// naming the file, so mistakes show up immediately rather than mid-battle.
/// </summary>
public sealed class BattlePresetCatalog
{
    public const string Party = "party";
    public const string Enemy = "enemy";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, BattlePreset> _byId;

    /// <param name="maps">Map files presets can name (3M.2); null: none.</param>
    public BattlePresetCatalog(string directory, CombatProfileCatalog profiles, MapCatalog? maps = null)
    {
        var presets = Directory.EnumerateFiles(directory, "*.json")
            .Order(StringComparer.Ordinal)
            .Select(path => Load(path, profiles, maps))
            .ToList();
        if (presets.Count == 0)
            throw new InvalidDataException($"No battle presets found in {directory}.");

        _byId = new Dictionary<string, BattlePreset>(StringComparer.Ordinal);
        foreach (var preset in presets)
            if (!_byId.TryAdd(preset.Id, preset))
                throw new InvalidDataException($"Two battle presets use the id '{preset.Id}'.");

        All = presets.OrderBy(p => p.Order).ThenBy(p => p.Name, StringComparer.Ordinal).ToList();
    }

    /// <param name="maps">Null: the shipped map files.</param>
    public static BattlePresetCatalog FromAppDirectory(CombatProfileCatalog profiles, MapCatalog? maps = null) =>
        new(Path.Combine(AppContext.BaseDirectory, "QuickBattle", "Presets"), profiles, maps ?? MapCatalog.FromAppDirectory());

    /// <summary>Presets in menu order.</summary>
    public IReadOnlyList<BattlePreset> All { get; }

    public BattlePreset? Find(string id) => _byId.GetValueOrDefault(id);

    // ----- Loading & validation -----

    internal static BattlePreset Load(string path, CombatProfileCatalog profiles, MapCatalog? maps = null)
    {
        var file = Path.GetFileName(path);
        PresetDto dto;
        try
        {
            dto = JsonSerializer.Deserialize<PresetDto>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidDataException("empty file");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Battle preset {file}: invalid JSON ({ex.Message})", ex);
        }

        string Fail(string message) => throw new InvalidDataException($"Battle preset {file}: {message}");

        if (string.IsNullOrWhiteSpace(dto.Id)) Fail("'id' is required");
        if (string.IsNullOrWhiteSpace(dto.Name)) Fail("'name' is required");
        // A map file (3M.2, SPRINT_3M M7) gives the size and the walls; otherwise 'grid' gives a blank map.
        MapDefinition? mapFile = null;
        if (dto.Map is not null)
        {
            if (dto.Grid is not null) Fail("give 'map' or 'grid', not both (a map file sets its own size)");
            mapFile = maps?.Find(dto.Map.Trim());
            if (mapFile is null) Fail($"'map' must name a map file (got '{dto.Map}')");
        }
        var grid = mapFile is { Map: var m } ? [m.Width, m.Height] : dto.Grid ?? [20, 20];
        if (grid.Length != 2) Fail("'grid' must be [width, height]");
        if (grid.Any(side => side < RulesConfig.MinGridSize || side > RulesConfig.MaxGridSize))
            Fail($"'grid' must be between {RulesConfig.MinGridSize} and {RulesConfig.MaxGridSize} on each side");
        var battleMap = mapFile?.Map ?? BattleMap.Open(grid[0], grid[1]);
        if (dto.Combatants is not { Count: > 0 }) Fail("'combatants' must list at least one combatant");

        var cells = new HashSet<(int, int)>();
        var combatants = new List<PresetCombatant>();
        foreach (var c in dto.Combatants!)
        {
            var who = string.IsNullOrWhiteSpace(c.Name) ? "a combatant" : c.Name;
            if (string.IsNullOrWhiteSpace(c.Name)) Fail("every combatant needs a 'name'");
            var side = c.Side?.Trim().ToLowerInvariant();
            if (side is not (Party or Enemy)) Fail($"{who}: 'side' must be \"party\" or \"enemy\"");
            // A combat profile, or a class at a level (H2.1, SPRINT_H2_1 K5): one or the other.
            bool byClass = c.Class is not null;
            if (byClass == (c.Profile is not null)) Fail($"{who}: give 'profile' or 'class', not both or neither");
            if (byClass && side != Party) Fail($"{who}: 'class' is for party combatants (monsters keep profiles)");
            if (!byClass && (c.Level is not null || c.Choices is not null)) Fail($"{who}: 'level' and 'choices' need a 'class'");
            var definition = byClass ? null : profiles.Find(c.Profile?.Trim());
            if (!byClass && definition is null) Fail($"{who}: 'profile' must name a combat profile (got '{c.Profile}')");
            if (c.Hp is <= 0) Fail($"{who}: 'hp' must be at least 1");
            if (c.StartHp is <= 0) Fail($"{who}: 'startHp' must be at least 1");
            if (c.Move is <= 0) Fail($"{who}: 'move' must be at least 1");
            if (c.Ap is < CombatProfileCatalog.MinAp or > CombatProfileCatalog.MaxApLimit)
                Fail($"{who}: 'ap' must be between {CombatProfileCatalog.MinAp} and {CombatProfileCatalog.MaxApLimit}");
            if (c.ConditionResist is < 0 or > CombatProfileCatalog.MaxConditionResist)
                Fail($"{who}: 'conditionResist' must be between 0 and {CombatProfileCatalog.MaxConditionResist}");
            if (c.Vision is < CombatProfileCatalog.MinVision or > RulesConfig.MaxVisionRange)
                Fail($"{who}: 'vision' must be between {CombatProfileCatalog.MinVision} and {RulesConfig.MaxVisionRange}");
            if (c.Perception is < 0 or > CombatProfileCatalog.MaxPerception)
                Fail($"{who}: 'perception' must be between 0 and {CombatProfileCatalog.MaxPerception}");
            if (c.Hidden == true && dto.Fog != true) Fail($"{who}: 'hidden' needs 'fog': true");
            if (c.Damage is not null)
            {
                try { DamageDie.Parse(c.Damage); }
                catch (FormatException) { Fail($"{who}: 'damage' must be a die like \"d6\""); }
            }
            if (c.At is not { Length: 2 }) Fail($"{who}: 'at' must be [x, y]");
            var (x, y) = (c.At![0], c.At[1]);
            if (x < 0 || y < 0 || x >= grid[0] || y >= grid[1]) Fail($"{who}: 'at' [{x}, {y}] is outside the grid");
            if (!battleMap.IsPassable(new GridPosition(x, y))) Fail($"{who}: 'at' [{x}, {y}] can't be stood on ({battleMap.TerrainAt(new GridPosition(x, y)).Name})");
            if (!cells.Add((x, y))) Fail($"{who}: cell [{x}, {y}] is already taken");
            if (side == Party && c.Ai == true) Fail($"{who}: party combatants can't be AI-controlled yet");

            // The named profile, or the class's build (H2.1), with any per-combatant overrides on top (CP16).
            var profile = byClass ? BuildClass(c, who, profiles, Fail) : definition!.Snapshot();
            profile.MaxHp = c.Hp ?? profile.MaxHp;
            profile.MovementRange = c.Move ?? profile.MovementRange;
            profile.Speed = c.Speed ?? profile.Speed;
            profile.MeleeAccuracy = c.MeleeAccuracy ?? profile.MeleeAccuracy;
            profile.RangedAccuracy = c.RangedAccuracy ?? profile.RangedAccuracy;
            if (c.Dodge is { } dodge) ProfileFields.Add(profile, ProfileFields.Dodge, dodge - profile.Dodge); // Defence moves with it
            profile.BaseDamage = c.Damage?.Trim() ?? profile.BaseDamage;
            profile.MaxAp = c.Ap ?? profile.MaxAp;
            profile.ConditionResist = c.ConditionResist ?? profile.ConditionResist;
            profile.VisionRange = c.Vision ?? profile.VisionRange; // 3C
            if (c.Perception is { } perception) profile.Perception = perception == 0 ? null : perception; // 3C.3
            if (c.OpportunityAttacks is { } oa) profile.OpportunityAttacks = oa ? null : false; // 3B.6
            profile.CanBeDowned = c.Downs; // null: by side (party goes down, enemies die) (3B.5)
            if (c.Abilities is not null) // replaces the profile's loadout (3B.3)
                profile.Abilities = profiles.Abilities.Resolve(c.Abilities.Select(id => id.Trim()),
                    message => new InvalidDataException($"Battle preset {file}: {who}: 'abilities': {message}"));
            if (c.LeyAffinities is not null) // replaces the profile's ley affinities (3M.5); [] = none
            {
                var affinities = profiles.Affinities.Resolve(c.LeyAffinities.Select(id => id.Trim()),
                    message => new InvalidDataException($"Battle preset {file}: {who}: 'leyAffinities': {message}"));
                profile.LeyAffinities = affinities.Count == 0 ? null : affinities;
            }

            if (c.StartHp > profile.MaxHp) Fail($"{who}: 'startHp' ({c.StartHp}) can't be more than max HP ({profile.MaxHp})");

            combatants.Add(new PresetCombatant(
                c.Name!.Trim(), side!, profile, x, y,
                IsAiControlled: side == Enemy && (c.Ai ?? true),
                StartHp: c.StartHp)
            {
                Hidden = c.Hidden ?? false,
                Escape = byClass ? profiles.Abilities.Find(profiles.Classes.Find(c.Class!.Trim())!.Escape) : null,
            });
        }

        if (combatants.All(c => c.Side != Party)) Fail("needs at least one party combatant");
        if (combatants.All(c => c.Side != Enemy)) Fail("needs at least one enemy");
        var intel = dto.Intel?.Trim() ?? IntelSharingModes.Shared;
        if (!IntelSharingModes.IsValid(intel)) Fail($"'intel' must be \"shared\" or \"callout\", not \"{dto.Intel}\"");
        if (intel == IntelSharingModes.CallOut && dto.Fog != true) Fail("'intel': \"callout\" needs 'fog': true");

        return new BattlePreset(dto.Id!.Trim(), dto.Name!.Trim(), dto.Description?.Trim() ?? "",
            dto.Order ?? 100, grid[0], grid[1], combatants,
            MapId: mapFile?.Id, MapName: mapFile?.Name, Terrain: battleMap.Terrain)
        {
            LeyPoints = battleMap.LeySpecs,
            Heights = battleMap.Heights,
            FogOfWar = dto.Fog ?? false,
            IntelSharing = intel,
        };
    }

    /// <summary>A class preset combatant's profile (K5): the class at its level (default 1) with its choices (default: first options).</summary>
    private static CombatProfileValues BuildClass(CombatantDto c, string who, CombatProfileCatalog profiles, Func<string, string> fail)
    {
        if (profiles.Classes.Find(c.Class!.Trim()) is null) fail($"{who}: 'class' must name a class (got '{c.Class}')");
        var choices = new Dictionary<int, string>();
        foreach (var (key, option) in c.Choices ?? [])
        {
            if (!int.TryParse(key, out var level)) fail($"{who}: 'choices': '{key}' isn't a level");
            choices[level] = option.Trim();
        }
        try
        {
            return CharacterBuild.Build(BuildInput.Of(c.Class.Trim(), c.Level ?? 1, choices), profiles.Classes);
        }
        catch (CharacterBuildException ex)
        {
            fail($"{who}: {ex.Message}");
            throw;
        }
    }

    private sealed class PresetDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public int? Order { get; set; }
        public int[]? Grid { get; set; }
        /// <summary>A map file's id (3M.2); its size and walls replace 'grid'.</summary>
        public string? Map { get; set; }
        /// <summary>Fog of war (3C, SPRINT_3C V5); default false.</summary>
        public bool? Fog { get; set; }
        /// <summary>How allies share sight (3C.2, SPRINT_3C S1): "shared" (default) or "callout" (needs fog).</summary>
        public string? Intel { get; set; }
        public List<CombatantDto>? Combatants { get; set; }
    }

    private sealed class CombatantDto
    {
        public string? Name { get; set; }
        public string? Side { get; set; }
        public string? Profile { get; set; }
        /// <summary>A class id instead of a profile (H2.1, SPRINT_H2_1 K5); party only.</summary>
        public string? Class { get; set; }
        /// <summary>The class level (default 1).</summary>
        public int? Level { get; set; }
        /// <summary>Level → option id (default: each level's first option).</summary>
        public Dictionary<string, string>? Choices { get; set; }
        public int? Hp { get; set; }
        /// <summary>HP at the start of the battle (default: max HP), e.g. to start someone hurt (3B.3).</summary>
        public int? StartHp { get; set; }
        public string? Damage { get; set; }
        public int? Speed { get; set; }
        public int? Move { get; set; }
        public int? MeleeAccuracy { get; set; }
        public int? RangedAccuracy { get; set; }
        public int? Dodge { get; set; }
        public int? Ap { get; set; }
        /// <summary>Percent chance (0–100) to resist a harmful condition from an enemy (3B.4 PR 2).</summary>
        public int? ConditionResist { get; set; }
        /// <summary>Makes passive opportunity attacks (3B.6); unset: the profile's (default yes).</summary>
        public bool? OpportunityAttacks { get; set; }
        /// <summary>Vision range in cells (3C); unset: the profile's.</summary>
        public int? Vision { get; set; }
        /// <summary>Spotting bonus 0–10 (3C.3).</summary>
        public int? Perception { get; set; }
        /// <summary>Starts Hidden from its enemies (3C.3); needs 'fog'.</summary>
        public bool? Hidden { get; set; }
        /// <summary>Goes Downed at 0 HP (true) or dies (false); unset: by side (3B.5).</summary>
        public bool? Downs { get; set; }
        /// <summary>Ability ids replacing the profile's loadout (3B.3).</summary>
        public List<string>? Abilities { get; set; }
        /// <summary>Ley affinity ids replacing the profile's (3M.5); an empty list means none.</summary>
        public List<string>? LeyAffinities { get; set; }
        public int[]? At { get; set; }
        public bool? Ai { get; set; }
    }
}
