using RpgGame.Api.Abilities;
using RpgGame.Api.CombatProfiles;
using RpgGame.Api.Ley;
using RpgGame.Rules;
using System.Text.Json;

namespace RpgGame.Api.Classes;

/// <summary>What one level 2–10 of a class grants (SPRINT_H2_1 K1, CP3): fixed gains and / or a choice of 2–3 options.</summary>
/// <param name="Gain">Numeric profile fields added at this level (<see cref="ProfileFields"/> names).</param>
/// <param name="Choice">Option ids (an ability id, <c>trait:&lt;id&gt;</c> or <c>affinity:&lt;id&gt;</c>); empty when there's no choice.</param>
public sealed record ClassLevel(
    int Level,
    IReadOnlyDictionary<string, int> Gain,
    IReadOnlyList<string> GainAbilities,
    IReadOnlyList<string> GainTraits,
    IReadOnlyList<string> Choice);

/// <summary>A class from <c>Classes/classes.json</c> (H2.1, SPRINT_H2_1 K1; CLASSES_AND_PROGRESSION.md CP2).</summary>
/// <param name="PrimaryAccuracy">"melee" or "ranged": the accuracy that grows at levels 3, 6 and 9 (checked, not a rule).</param>
/// <param name="Base">Level-1 numeric values (every <see cref="ProfileFields.Numeric"/> field).</param>
/// <param name="BaseDamage">Level-1 damage die; stands in for the class's weapon until H2.3 (CP9).</param>
/// <param name="PerLevel">Added at every level after 1.</param>
/// <param name="Abilities">Level-1 abilities.</param>
/// <param name="Traits">Level-1 traits.</param>
/// <param name="Levels">Levels 2–10, all of them.</param>
/// <param name="WorldTraits">Kind-4 traits (H2.4), listed so the class file is complete; skipped for now.</param>
public sealed record ClassDefinition(
    string Id,
    string Name,
    string Role,
    string Description,
    string PrimaryAccuracy,
    IReadOnlyDictionary<string, int> Base,
    string BaseDamage,
    IReadOnlyDictionary<string, int> PerLevel,
    IReadOnlyList<string> Abilities,
    IReadOnlyList<string> Traits,
    IReadOnlyList<string> LeyAffinities,
    IReadOnlyList<string> WeaponProficiencies,
    IReadOnlyList<string> ArmourProficiencies,
    IReadOnlyDictionary<int, ClassLevel> Levels,
    IReadOnlyList<string> WorldTraits)
{
    /// <summary>Stamina values at every level, for battles with the stamina rules (SPRINT_STAMINA_PROTOTYPE T2); null = none.</summary>
    public Domain.Entities.StaminaValues? Stamina { get; init; }

    /// <summary>
    /// The ability id it gets on top of its loadout in battles with the stamina rules (SPRINT_STAMINA_PROTOTYPE E1, E2); null = none.
    /// </summary>
    public string? Escape { get; init; }

    public ClassLevel Level(int level) => Levels[level];
}

/// <summary>A parsed choice option (CP4): an ability (or upgrade), a trait or a second ley affinity.</summary>
public readonly record struct ChoiceOption(ChoiceKind Kind, string Id)
{
    public const string TraitPrefix = "trait:", AffinityPrefix = "affinity:";

    /// <summary>Parses an option id; null for an unknown prefix ("foo:bar").</summary>
    public static ChoiceOption? Parse(string option)
    {
        if (option.StartsWith(TraitPrefix, StringComparison.Ordinal)) return new(ChoiceKind.Trait, option[TraitPrefix.Length..]);
        if (option.StartsWith(AffinityPrefix, StringComparison.Ordinal)) return new(ChoiceKind.Affinity, option[AffinityPrefix.Length..]);
        return option.Contains(':') ? null : new(ChoiceKind.Ability, option);
    }
}

public enum ChoiceKind { Ability, Trait, Affinity }

/// <summary>
/// Loads and validates the classes in <c>Classes/classes.json</c> once (H2.1, SPRINT_H2_1 K1, K2). A broken file stops
/// startup with a message naming the class and the field. Needs the ability, ley affinity and trait catalogs, so it's loaded
/// by <see cref="CombatProfileCatalog.FromAppDirectory"/> after them and reached through <see cref="CombatProfileCatalog.Classes"/>.
/// </summary>
public sealed class ClassCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public const int MinLevel = 1, MaxLevel = 10;

    /// <summary>The levels whose fixed gain must include +1 primary accuracy (CP3).</summary>
    public static readonly IReadOnlyList<int> PrimaryAccuracyLevels = [3, 6, 9];

    /// <summary>Proficiency categories (CP9).</summary>
    public static readonly IReadOnlyList<string> WeaponCategories = ["light", "heavy", "shield", "ranged", "focus"];
    public static readonly IReadOnlyList<string> ArmourCategories = ["light", "medium", "heavy"];

    /// <summary>Base fields a class must give (the rest default like profiles: vision 8, perception 0, condition resist 0).</summary>
    private static readonly string[] RequiredBase =
        [ProfileFields.Hp, ProfileFields.Move, ProfileFields.Speed, ProfileFields.MeleeAccuracy, ProfileFields.RangedAccuracy,
         ProfileFields.Dodge, ProfileFields.Ap];

    private readonly Dictionary<string, ClassDefinition> _byId;

    public ClassCatalog(IReadOnlyList<ClassDefinition> classes, AbilityCatalog? abilities = null, AffinityCatalog? affinities = null,
        TraitCatalog? traits = null)
    {
        Abilities = abilities ?? AbilityCatalog.Empty;
        Affinities = affinities ?? AffinityCatalog.Empty;
        Traits = traits ?? TraitCatalog.Empty;
        _byId = new Dictionary<string, ClassDefinition>(StringComparer.Ordinal);
        foreach (var c in classes)
        {
            if (!_byId.TryAdd(c.Id, c))
                throw new InvalidDataException($"Two classes use the id '{c.Id}'.");
            CheckReferences(c);
        }
        All = classes;
    }

    public static ClassCatalog Empty { get; } = new([]);

    public static ClassCatalog FromFile(string path, AbilityCatalog? abilities = null, AffinityCatalog? affinities = null,
        TraitCatalog? traits = null) => new(Load(path), abilities, affinities, traits);

    /// <summary>Classes in file order.</summary>
    public IReadOnlyList<ClassDefinition> All { get; }

    public AbilityCatalog Abilities { get; }
    public AffinityCatalog Affinities { get; }
    public TraitCatalog Traits { get; }

    public ClassDefinition? Find(string? id) => id is null ? null : _byId.GetValueOrDefault(id);

    // ----- Cross-catalog checks -----

    /// <summary>
    /// Ids that need the other catalogs (K1): abilities, traits and affinities exist; an upgrade isn't a level-1 ability and its
    /// base can be in the loadout before the level that offers it, on some path; a second affinity isn't the class's own.
    /// </summary>
    private void CheckReferences(ClassDefinition c)
    {
        string Fail(string message) => throw new InvalidDataException($"Classes: {c.Id}: {message}");

        foreach (var id in c.Abilities)
        {
            if (Abilities.Find(id) is null) Fail($"'abilities': unknown ability '{id}'");
            if (Abilities.BaseOf(id) is { } b) Fail($"'abilities': '{id}' upgrades '{b}', so it can't be a level-1 ability");
        }
        if (c.Escape is { } escape && Abilities.Find(escape) is null) Fail($"'escape': unknown ability '{escape}'");
        foreach (var id in c.Traits)
            if (Traits.Find(id) is null) Fail($"'traits': unknown trait '{id}'");
        foreach (var id in c.LeyAffinities)
            if (Affinities.Find(id) is null) Fail($"'leyAffinities': unknown ley affinity '{id}'");

        // Abilities the class could have by now, on some path: level 1, then every gain and every option offered so far.
        var reachable = new HashSet<string>(c.Abilities, StringComparer.Ordinal);
        for (int level = 2; level <= MaxLevel; level++)
        {
            var l = c.Levels[level];
            var addedHere = new List<string>();
            foreach (var id in l.GainAbilities)
            {
                if (Abilities.Find(id) is null) Fail($"level {level}: 'gain': unknown ability '{id}'");
                addedHere.Add(id);
            }
            foreach (var id in l.GainTraits)
                if (Traits.Find(id) is null) Fail($"level {level}: 'gain': unknown trait '{id}'");
            foreach (var option in l.Choice)
            {
                var parsed = ChoiceOption.Parse(option)!.Value;
                switch (parsed.Kind)
                {
                    case ChoiceKind.Ability:
                        if (Abilities.Find(parsed.Id) is null) Fail($"level {level}: 'choice': unknown ability '{parsed.Id}'");
                        addedHere.Add(parsed.Id);
                        break;
                    case ChoiceKind.Trait:
                        if (Traits.Find(parsed.Id) is null) Fail($"level {level}: 'choice': unknown trait '{parsed.Id}'");
                        break;
                    case ChoiceKind.Affinity:
                        if (Affinities.Find(parsed.Id) is null) Fail($"level {level}: 'choice': unknown ley affinity '{parsed.Id}'");
                        if (c.LeyAffinities.Contains(parsed.Id))
                            Fail($"level {level}: 'choice': '{option}' is the class's own ley affinity");
                        break;
                }
            }
            foreach (var id in addedHere)
                if (Abilities.BaseOf(id) is { } b && !reachable.Contains(b))
                    Fail($"level {level}: '{id}' upgrades '{b}', which the class can't have before level {level}");
            reachable.UnionWith(addedHere);
        }
    }

    // ----- Loading & validation -----

    internal static List<ClassDefinition> Load(string path)
    {
        var file = Path.GetFileName(path);
        FileDto dto;
        try
        {
            dto = JsonSerializer.Deserialize<FileDto>(File.ReadAllText(path), JsonOptions)
                ?? throw new InvalidDataException("empty file");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Classes {file}: invalid JSON ({ex.Message})", ex);
        }

        return (dto.Classes ?? []).Select(c => Validate(c, file)).ToList();
    }

    private static ClassDefinition Validate(ClassDto c, string file)
    {
        var who = string.IsNullOrWhiteSpace(c.Id) ? "a class" : c.Id;
        string Fail(string message) => throw new InvalidDataException($"Classes {file}: {who}: {message}");

        if (string.IsNullOrWhiteSpace(c.Id)) Fail("'id' is required");
        if (string.IsNullOrWhiteSpace(c.Name)) Fail("'name' is required");
        if (string.IsNullOrWhiteSpace(c.Role)) Fail("'role' is required");
        var primary = c.PrimaryAccuracy?.Trim().ToLowerInvariant();
        if (primary is not ("melee" or "ranged")) Fail("'primaryAccuracy' must be \"melee\" or \"ranged\"");

        // base: every profile field; the damage die is the one string.
        var baseValues = new Dictionary<string, int>(StringComparer.Ordinal);
        string? damage = null;
        if (c.Base is null) Fail("'base' is required");
        foreach (var (field, value) in c.Base!)
        {
            if (field == ProfileFields.Damage)
            {
                damage = value.ValueKind == JsonValueKind.String ? value.GetString()!.Trim().ToLowerInvariant() : null;
                try { DamageDie.Parse(damage ?? ""); }
                catch (FormatException) { Fail("'base': 'damage' must be a die like \"d6\""); }
                continue;
            }
            if (!ProfileFields.IsNumeric(field)) Fail($"'base': unknown field '{field}'");
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out _)) Fail($"'base': '{field}' must be a whole number");
            baseValues[field] = value.GetInt32();
        }
        if (damage is null) Fail("'base': 'damage' is required");
        foreach (var field in RequiredBase)
            if (!baseValues.ContainsKey(field)) Fail($"'base': '{field}' is required");
        baseValues.TryAdd(ProfileFields.VisionRange, RulesConfig.DefaultVisionRange);
        baseValues.TryAdd(ProfileFields.Perception, 0);
        baseValues.TryAdd(ProfileFields.ConditionResist, 0);
        if (baseValues[ProfileFields.Hp] < 1) Fail("'base': 'hp' must be at least 1");
        if (baseValues[ProfileFields.Move] < 1) Fail("'base': 'move' must be at least 1");
        if (baseValues[ProfileFields.Ap] is < CombatProfileCatalog.MinAp or > CombatProfileCatalog.MaxApLimit)
            Fail($"'base': 'ap' must be between {CombatProfileCatalog.MinAp} and {CombatProfileCatalog.MaxApLimit}");
        if (baseValues[ProfileFields.VisionRange] is < CombatProfileCatalog.MinVision or > RulesConfig.MaxVisionRange)
            Fail($"'base': 'visionRange' must be between {CombatProfileCatalog.MinVision} and {RulesConfig.MaxVisionRange}");
        if (baseValues[ProfileFields.Perception] is < 0 or > CombatProfileCatalog.MaxPerception)
            Fail($"'base': 'perception' must be between 0 and {CombatProfileCatalog.MaxPerception}");
        if (baseValues[ProfileFields.ConditionResist] is < 0 or > CombatProfileCatalog.MaxConditionResist)
            Fail($"'base': 'conditionResist' must be between 0 and {CombatProfileCatalog.MaxConditionResist}");

        var perLevel = Numbers(c.PerLevel, "'perLevel'", Fail);

        var abilities = Ids(c.Abilities, "'abilities'", Fail);
        var traits = Ids(c.Traits, "'traits'", Fail);
        var affinities = Ids(c.LeyAffinities, "'leyAffinities'", Fail);
        var weapons = Ids(c.Proficiencies?.Weapons, "'proficiencies.weapons'", Fail);
        var armour = Ids(c.Proficiencies?.Armour, "'proficiencies.armour'", Fail);
        if (weapons.FirstOrDefault(w => !WeaponCategories.Contains(w)) is { } badWeapon)
            Fail($"'proficiencies.weapons': '{badWeapon}' isn't a weapon category ({string.Join(", ", WeaponCategories)})");
        if (armour.FirstOrDefault(a => !ArmourCategories.Contains(a)) is { } badArmour)
            Fail($"'proficiencies.armour': '{badArmour}' isn't an armour category ({string.Join(", ", ArmourCategories)})");

        // levels: every one of 2–10, so a class file reads as its whole table.
        var levels = new Dictionary<int, ClassLevel>();
        foreach (var (key, level) in c.Levels ?? [])
        {
            if (!int.TryParse(key, out var n) || n.ToString() != key || n is < 2 or > MaxLevel)
                Fail($"'levels': '{key}' isn't a level from 2 to {MaxLevel}");
            levels[n] = ValidateLevel(n, level ?? new LevelDto(), Fail);
        }
        for (int n = 2; n <= MaxLevel; n++)
            if (!levels.ContainsKey(n)) Fail($"'levels': level {n} is missing (list every level 2–{MaxLevel}, even an empty one)");

        var primaryField = primary == "melee" ? ProfileFields.MeleeAccuracy : ProfileFields.RangedAccuracy;
        foreach (var n in PrimaryAccuracyLevels)
            if (levels[n].Gain.GetValueOrDefault(primaryField) <= 0)
                Fail($"level {n}: the gain should raise the primary accuracy ('{primaryField}': 1)");

        return new ClassDefinition(
            c.Id!.Trim(), c.Name!.Trim(), c.Role!.Trim(), c.Description?.Trim() ?? "", primary!,
            baseValues, damage!, perLevel, abilities, traits, affinities, weapons, armour, levels,
            Ids(c.WorldTraits, "'worldTraits'", Fail)) { Stamina = c.Stamina?.ToValues(Fail), Escape = c.Escape?.Trim() };
    }

    private static ClassLevel ValidateLevel(int n, LevelDto l, Func<string, string> fail)
    {
        string Fail(string message) => fail($"level {n}: {message}");

        var gain = new Dictionary<string, int>(StringComparer.Ordinal);
        var gainAbilities = new List<string>();
        var gainTraits = new List<string>();
        foreach (var (field, value) in l.Gain ?? [])
        {
            if (field is "abilities" or "traits")
            {
                if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String))
                    Fail($"'gain': '{field}' must be a list of ids");
                (field == "abilities" ? gainAbilities : gainTraits).AddRange(value.EnumerateArray().Select(e => e.GetString()!.Trim()));
                continue;
            }
            if (!ProfileFields.IsNumeric(field)) Fail($"'gain': unknown field '{field}'");
            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out _)) Fail($"'gain': '{field}' must be a whole number");
            gain[field] = value.GetInt32();
        }

        var choice = (l.Choice ?? []).Select(o => o.Trim()).ToList();
        if (l.Choice is not null && choice.Count is < 2 or > 3) Fail($"'choice' must offer 2 or 3 options (it offers {choice.Count})");
        if (choice.Distinct().Count() != choice.Count) Fail("'choice' lists an option twice");
        foreach (var option in choice)
            if (ChoiceOption.Parse(option) is not { } parsed || parsed.Id.Length == 0)
                Fail($"'choice': '{option}' must be an ability id, \"trait:<id>\" or \"affinity:<id>\"");

        return new ClassLevel(n, gain, gainAbilities, gainTraits, choice);
    }

    private static Dictionary<string, int> Numbers(Dictionary<string, int>? fields, string what, Func<string, string> fail)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (field, amount) in fields ?? [])
        {
            if (!ProfileFields.IsNumeric(field)) fail($"{what}: unknown field '{field}'");
            result[field] = amount;
        }
        return result;
    }

    private static List<string> Ids(List<string>? ids, string what, Func<string, string> fail)
    {
        var list = (ids ?? []).Select(id => id.Trim()).ToList();
        if (list.Any(id => id.Length == 0)) fail($"{what}: an id is empty");
        if (list.GroupBy(id => id).FirstOrDefault(g => g.Count() > 1) is { } twice) fail($"{what}: '{twice.Key}' is listed twice");
        return list;
    }

    private sealed class FileDto
    {
        public List<ClassDto>? Classes { get; set; }
    }

    private sealed class ClassDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Role { get; set; }
        public string? Description { get; set; }
        public string? PrimaryAccuracy { get; set; }
        public Dictionary<string, JsonElement>? Base { get; set; }
        public Dictionary<string, int>? PerLevel { get; set; }
        public List<string>? Abilities { get; set; }
        public List<string>? Traits { get; set; }
        public List<string>? WorldTraits { get; set; }
        public List<string>? LeyAffinities { get; set; }
        public ProficienciesDto? Proficiencies { get; set; }
        public Dictionary<string, LevelDto?>? Levels { get; set; }
        public StaminaFile? Stamina { get; set; }
        public string? Escape { get; set; }
    }

    private sealed class ProficienciesDto
    {
        public List<string>? Weapons { get; set; }
        public List<string>? Armour { get; set; }
    }

    private sealed class LevelDto
    {
        public Dictionary<string, JsonElement>? Gain { get; set; }
        public List<string>? Choice { get; set; }
    }
}
