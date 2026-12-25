using RpgGame.Api.Conditions;
using RpgGame.Domain.Entities;
using System.Text.Json;

namespace RpgGame.Api.Classes;

/// <summary>
/// A class trait from <c>Classes/traits.json</c> (H2.1, SPRINT_H2_1 T1; CLASSES_AND_PROGRESSION.md CP7). Exactly one kind:
/// a profile modifier (kind 1: <see cref="Profile"/> and / or <see cref="ProfilePerLevel"/>, folded into the build's numbers),
/// an always-on modifier (kind 2: <see cref="Modifiers"/>, applied by the rules engine as a derived condition, optionally
/// behind a <see cref="Gate"/>) or a rule hook (kind 3: <see cref="Hook"/>, typed values on the combat profile, T5). A
/// <see cref="ComingSoon"/> trait has no kind yet (0): a rule hook not built yet, with no stand-in (SPRINT_H2_1 K6).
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

    /// <summary>Kind 2: when the modifiers apply, <see cref="TraitGates.Always"/> or <see cref="TraitGates.BelowHalfHp"/> (T3).</summary>
    public string Gate { get; init; } = TraitGates.Always;

    /// <summary>Kind 3: the profile hook values it sets (T5); null otherwise.</summary>
    public TraitHook? Hook { get; init; }

    /// <summary>1 (profile modifier), 2 (always-on modifier), 3 (rule hook) or 0 (<see cref="ComingSoon"/>: no effect yet).</summary>
    public int Kind => ComingSoon ? 0 : Hook is not null ? 3 : Modifiers is null ? 1 : 2;

    /// <summary>
    /// The stored copy for a combatant's profile (T4): always-on traits carry their modifiers and gate. A hook's values go on
    /// the profile itself (<see cref="TraitHook"/>), so its copy here is only for tooltips.
    /// </summary>
    public TraitValues ToValues() => new()
    {
        Id = Id, Name = Name, Description = Description, Modifiers = Modifiers?.Copy(), Gate = Gate,
    };
}

/// <summary>When an always-on trait's modifiers apply (SPRINT_H2_1 T3), as written in traits.json and stored.</summary>
public static class TraitGates
{
    public const string Always = "always";

    /// <summary>While its owner is below half its max HP (Bloodlust).</summary>
    public const string BelowHalfHp = "below_half_hp";

    public static readonly IReadOnlyList<string> All = [Always, BelowHalfHp];
}

/// <summary>
/// What a rule-hook trait sets on the combat profile (H2.1, SPRINT_H2_1 T5): typed values the rules engine reads in one place
/// each, never a trait name. Several traits combine: costs take the lowest, bonuses add up.
/// </summary>
/// <param name="ApCosts">Basic actions' AP cost by wire type (T6: Field Medic <c>stabilize</c> 1; Relentless, Slippery
/// <c>disengage</c> 1).</param>
/// <param name="ChannelingPowerBonus">Added to a ley cell's power while Channeling, max 4 (T7: Ley-Touched).</param>
/// <param name="AmbushAccuracy">Extra accuracy attacking from hiding (T8: Ambusher).</param>
/// <param name="AmbushDamage">Extra damage attacking from hiding (T8: Ambusher).</param>
public sealed record TraitHook(IReadOnlyDictionary<string, int> ApCosts, int ChannelingPowerBonus, int AmbushAccuracy, int AmbushDamage);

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

        bool profileKind = t.Profile is not null || t.ProfilePerLevel is not null;
        int kinds = (profileKind ? 1 : 0) + (t.Modifiers is not null ? 1 : 0) + (t.Hook is not null ? 1 : 0);
        if (t.Gate is not null && t.Modifiers is null) Fail("'gate' is only for always-on 'modifiers'");
        if (t.ComingSoon == true)
        {
            // A rule hook not built yet (SPRINT_H2_1 K6): no effect, and no stand-in to give it one.
            if (kinds > 0) Fail("a 'comingSoon' trait has no effect yet; drop 'comingSoon' to give it one");
            if (t.StandIn == true) Fail("a trait is either 'comingSoon' (no effect yet) or a 'standIn', not both");
            return new TraitDefinition(t.Id!.Trim(), t.Name!.Trim(), t.Description!.Trim(), ComingSoon: true);
        }
        if (kinds != 1)
            Fail("give exactly one kind: 'profile' / 'profilePerLevel' (a profile modifier), 'modifiers' (always on) or 'hook' (a rule hook)");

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

        if (t.Hook is { } h)
        {
            if (t.StandIn == true) Fail("a 'hook' is the real thing: drop 'standIn'");
            return new TraitDefinition(t.Id!.Trim(), t.Name!.Trim(), t.Description!.Trim()) { Hook = ValidateHook(h, Fail) };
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
        var gate = t.Gate?.Trim().ToLowerInvariant() ?? TraitGates.Always;
        if (!TraitGates.All.Contains(gate)) Fail($"'gate' must be one of {string.Join(", ", TraitGates.All)}");
        return new TraitDefinition(t.Id!.Trim(), t.Name!.Trim(), t.Description!.Trim(), t.StandIn ?? false) { Modifiers = values, Gate = gate };
    }

    /// <summary>Most a hook may add to ambush accuracy or damage.</summary>
    public const int MaxAmbushBonus = 10;

    /// <summary>The basic actions a hook may re-price (wire types; never "ability", which carries its own cost).</summary>
    public static readonly IReadOnlyList<string> HookActionTypes =
        ["move", "disengage", "melee_attack", "ranged_attack", "defend", "stabilize", "call_out", "escape"];

    private static TraitHook ValidateHook(HookDto h, Func<string, string> fail)
    {
        var costs = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (type, ap) in h.ApCosts ?? [])
        {
            if (!HookActionTypes.Contains(type))
                fail($"'hook.apCosts': '{type}' isn't a basic action ({string.Join(", ", HookActionTypes)})");
            if (ap is < 0 or > CombatProfiles.CombatProfileCatalog.MaxApLimit)
                fail($"'hook.apCosts': '{type}' must be between 0 and {CombatProfiles.CombatProfileCatalog.MaxApLimit}");
            costs[type] = ap;
        }
        int power = h.ChannelingPowerBonus ?? 0, accuracy = h.AmbushAccuracy ?? 0, damage = h.AmbushDamage ?? 0;
        if (power is < 0 or > Rules.RulesConfig.MaxLeyPower)
            fail($"'hook.channelingPowerBonus' must be between 0 and {Rules.RulesConfig.MaxLeyPower}");
        if (accuracy is < 0 or > MaxAmbushBonus) fail($"'hook.ambushAccuracy' must be between 0 and {MaxAmbushBonus}");
        if (damage is < 0 or > MaxAmbushBonus) fail($"'hook.ambushDamage' must be between 0 and {MaxAmbushBonus}");
        if (costs.Count == 0 && power == 0 && accuracy == 0 && damage == 0) fail("'hook' must set something");
        return new TraitHook(costs, power, accuracy, damage);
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

    private sealed class HookDto
    {
        public Dictionary<string, int>? ApCosts { get; set; }
        public int? ChannelingPowerBonus { get; set; }
        public int? AmbushAccuracy { get; set; }
        public int? AmbushDamage { get; set; }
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
        /// <summary>Kind 3 (SPRINT_H2_1 T5).</summary>
        public HookDto? Hook { get; set; }
        /// <summary>Kind 2's gate: "always" (default) or "below_half_hp".</summary>
        public string? Gate { get; set; }
        /// <summary>Kind 4 (H2.4); read only to refuse it.</summary>
        public JsonElement? World { get; set; }
    }
}
