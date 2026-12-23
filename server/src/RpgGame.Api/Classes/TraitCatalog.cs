using RpgGame.Api.Conditions;
using RpgGame.Domain.Entities;
using System.Text.Json;

namespace RpgGame.Api.Classes;

/// <summary>
/// A class trait from <c>Classes/traits.json</c> (H2.1, SPRINT_H2_1 T1; CLASSES_AND_PROGRESSION.md CP7). Exactly one kind:
/// a profile modifier (kind 1: <see cref="Profile"/> and / or <see cref="ProfilePerLevel"/>, folded into the build's numbers)
/// or an always-on modifier (kind 2: <see cref="Modifiers"/>, applied by the rules engine as a derived condition). A
/// <see cref="ComingSoon"/> trait has no kind yet (0): a signature rule hook with no stand-in, inert until PR 2b builds it
/// (SPRINT_H2_1 K6).
/// </summary>
/// <param name="StandIn">A later-level rule hook shipped as its bracketed stand-in (T2): shown in dev builds only.</param>
/// <param name="ComingSoon">A rule hook not built yet and with no stand-in: listed on the profile, does nothing.</param>
public sealed record TraitDefinition(string Id, string Name, string Description, bool StandIn = false, bool ComingSoon = false)
{
    /// <summary>Kind 1: added to the profile once.</summary>
    public IReadOnlyDictionary<string, int> Profile { get; init; } = new Dictionary<string, int>();

    /// <summary>Kind 1: added to the profile once per level gained (level − 1).</summary>
    public IReadOnlyDictionary<string, int> ProfilePerLevel { get; init; } = new Dictionary<string, int>();

    /// <summary>Kind 2: always-on modifiers (accuracy, dodge, damage dealt, damage taken); null for kind 1.</summary>
    public ModifierValues? Modifiers { get; init; }

    /// <summary>1 (profile modifier), 2 (always-on modifier) or 0 (<see cref="ComingSoon"/>: no effect yet).</summary>
    public int Kind => ComingSoon ? 0 : Modifiers is null ? 1 : 2;

    /// <summary>The stored copy for a combatant's profile (T4): always-on traits carry their modifiers.</summary>
    public TraitValues ToValues() => new()
    {
        Id = Id, Name = Name, Description = Description, Modifiers = Modifiers?.Copy(),
    };
}

/// <summary>
/// Loads and validates the class traits in <c>Classes/traits.json</c> once (H2.1, SPRINT_H2_1 T1). A broken file stops
/// startup with a message naming the trait, like <see cref="ConditionCatalog"/>. Loaded before <see cref="ClassCatalog"/>.
/// </summary>
public sealed class TraitCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Most a profile-modifier trait may add to (or take off) one field.</summary>
    public const int MaxProfileChange = 50;

    private readonly Dictionary<string, TraitDefinition> _byId;

    public TraitCatalog(IReadOnlyList<TraitDefinition> traits)
    {
        _byId = new Dictionary<string, TraitDefinition>(StringComparer.Ordinal);
        foreach (var t in traits)
            if (!_byId.TryAdd(t.Id, t))
                throw new InvalidDataException($"Two traits use the id '{t.Id}'.");
        All = traits;
    }

    public static TraitCatalog Empty { get; } = new([]);

    public static TraitCatalog FromFile(string path) => new(Load(path));

    /// <summary>The shipped traits.</summary>
    public static TraitCatalog FromAppDirectory() =>
        FromFile(Path.Combine(AppContext.BaseDirectory, "Classes", "traits.json"));

    /// <summary>Traits in file order.</summary>
    public IReadOnlyList<TraitDefinition> All { get; }

    public TraitDefinition? Find(string? id) => id is null ? null : _byId.GetValueOrDefault(id);

    // ----- Loading & validation -----

    internal static List<TraitDefinition> Load(string path)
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
            throw new InvalidDataException($"Traits {file}: invalid JSON ({ex.Message})", ex);
        }

        return (dto.Traits ?? []).Select(t => Validate(t, file)).ToList();
    }

    private static TraitDefinition Validate(TraitDto t, string file)
    {
        var who = string.IsNullOrWhiteSpace(t.Id) ? "a trait" : t.Id;
        string Fail(string message) => throw new InvalidDataException($"Traits {file}: {who}: {message}");

        if (string.IsNullOrWhiteSpace(t.Id)) Fail("'id' is required");
        if (string.IsNullOrWhiteSpace(t.Name)) Fail("'name' is required");
        if (string.IsNullOrWhiteSpace(t.Description)) Fail("'description' is required (the class picker and tooltips show it)");
        if (t.World is not null) Fail("world traits (kind 4) come with the world map (H2.4); list them in a class's 'worldTraits'");
        if (t.Hook is not null) Fail("rule hooks (kind 3) aren't built yet (SPRINT_H2_1 PR 2b); ship a stand-in with \"standIn\": true");

        bool profileKind = t.Profile is not null || t.ProfilePerLevel is not null;
        if (t.ComingSoon == true)
        {
            // A signature hook waiting for PR 2b (SPRINT_H2_1 K6): no effect, and no stand-in to give it one.
            if (profileKind || t.Modifiers is not null)
                Fail("a 'comingSoon' trait has no effect yet; drop 'comingSoon' to give it one");
            if (t.StandIn == true) Fail("a trait is either 'comingSoon' (no effect yet) or a 'standIn', not both");
            return new TraitDefinition(t.Id!.Trim(), t.Name!.Trim(), t.Description!.Trim(), ComingSoon: true);
        }
        if (profileKind == (t.Modifiers is not null))
            Fail("give exactly one kind: 'profile' / 'profilePerLevel' (a profile modifier) or 'modifiers' (always on)");

        if (profileKind)
        {
            var profile = ValidateProfile(t.Profile, "profile", Fail);
            var perLevel = ValidateProfile(t.ProfilePerLevel, "profilePerLevel", Fail);
            if (profile.Count == 0 && perLevel.Count == 0) Fail("'profile' / 'profilePerLevel' must change something");
            return new TraitDefinition(t.Id!.Trim(), t.Name!.Trim(), t.Description!.Trim(), t.StandIn ?? false)
            {
                Profile = profile, ProfilePerLevel = perLevel,
            };
        }

        // Always on (T3): only what an attack reads. Budgets belong in 'profile'; a permanent block or periodic isn't a trait.
        var m = t.Modifiers!;
        if (m.Movement is not (null or 0) || m.Ap is not (null or 0))
            Fail("'modifiers' can't change movement or AP (use 'profile', which changes the budget itself)");
        if (m.Periodic is not null) Fail("'modifiers' can't have a periodic effect");
        if (m.Blocks is { Count: > 0 }) Fail("'modifiers' can't block anything");
        if (m.CooldownReduction is not null || m.HealingDone is not null)
            Fail("'cooldownReduction' and 'healingDone' are only for ley affinities");
        var values = ConditionCatalog.ValidateModifiers(m, Fail, "modifier");
        if (values is { Accuracy: 0, Dodge: 0, DamageDealt: 0, DamageTaken: null }) Fail("'modifiers' must change something");
        return new TraitDefinition(t.Id!.Trim(), t.Name!.Trim(), t.Description!.Trim(), t.StandIn ?? false) { Modifiers = values };
    }

    private static Dictionary<string, int> ValidateProfile(Dictionary<string, int>? fields, string what, Func<string, string> fail)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (field, amount) in fields ?? [])
        {
            if (!ProfileFields.IsNumeric(field))
                fail($"'{what}': unknown field '{field}' (use {string.Join(", ", ProfileFields.Numeric)})");
            if (amount is < -MaxProfileChange or > MaxProfileChange)
                fail($"'{what}': '{field}' must be between -{MaxProfileChange} and {MaxProfileChange}");
            if (amount != 0) result[field] = amount;
        }
        return result;
    }

    private sealed class FileDto
    {
        public List<TraitDto>? Traits { get; set; }
    }

    private sealed class TraitDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public bool? StandIn { get; set; }
        public bool? ComingSoon { get; set; }
        public Dictionary<string, int>? Profile { get; set; }
        public Dictionary<string, int>? ProfilePerLevel { get; set; }
        public ConditionCatalog.ModifiersDto? Modifiers { get; set; }
        /// <summary>Kind 3 (PR 2b); read only to refuse it.</summary>
        public JsonElement? Hook { get; set; }
        /// <summary>Kind 4 (H2.4); read only to refuse it.</summary>
        public JsonElement? World { get; set; }
    }
}
