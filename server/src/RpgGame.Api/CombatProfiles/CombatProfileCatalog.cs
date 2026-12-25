using RpgGame.Api.Abilities;
using RpgGame.Api.Classes;
using RpgGame.Api.Conditions;
using RpgGame.Api.Ley;
using RpgGame.Domain.Entities;
using RpgGame.Rules;
using System.Text.Json;

namespace RpgGame.Api.CombatProfiles;

/// <summary>A hand-authored combat profile preset from <c>CombatProfiles/profiles.json</c>.</summary>
/// <param name="Side">"party", "enemy" or "any"; only used to order pick lists.</param>
/// <param name="AbilityIds">The loadout, as ability ids from <c>Abilities/abilities.json</c> (3B.3).</param>
public sealed record CombatProfileDefinition(
    string Id,
    string Name,
    string Description,
    string Side,
    int MaxHp,
    int MovementRange,
    int Speed,
    int MeleeAccuracy,
    int RangedAccuracy,
    int Dodge,
    string BaseDamage,
    int MaxAp = CombatProfile.DefaultMaxAp,
    IReadOnlyList<string>? AbilityIds = null)
{
    /// <summary>The loadout's full definitions, filled in by <see cref="CombatProfileCatalog"/> from <see cref="AbilityIds"/>.</summary>
    public IReadOnlyList<AbilityValues> Abilities { get; init; } = [];

    /// <summary>Percent chance (0–100) to resist a harmful condition from an enemy (3B.4 PR 2).</summary>
    public int ConditionResist { get; init; }

    /// <summary>Makes passive opportunity attacks (3B.6). Stored only when false, so ordinary rows stay as they were.</summary>
    public bool OpportunityAttacks { get; init; } = true;

    /// <summary>How far it sees, in cells (Phase 3C, SPRINT_3C V3).</summary>
    public int VisionRange { get; init; } = RulesConfig.DefaultVisionRange;

    /// <summary>Bonus to spotting Hidden enemies (3C.3, SPRINT_3C H7). Stored only when above 0.</summary>
    public int Perception { get; init; }

    /// <summary>Ley affinity ids from <c>Ley/affinities.json</c> (3M.5, SPRINT_3M M17).</summary>
    public IReadOnlyList<string> AffinityIds { get; init; } = [];

    /// <summary>The affinities' full definitions, filled in by <see cref="CombatProfileCatalog"/> from <see cref="AffinityIds"/>.</summary>
    public IReadOnlyList<AffinityValues> Affinities { get; init; } = [];

    /// <summary>Stamina values, for battles with the stamina rules (SPRINT_STAMINA_PROTOTYPE T2); null = none.</summary>
    public StaminaValues? Stamina { get; init; }

    /// <summary>A fresh copy of these values to store on a combatant.</summary>
    public CombatProfileValues Snapshot() => new()
    {
        ProfileId = Id,
        ProfileName = Name,
        MaxHp = MaxHp,
        MovementRange = MovementRange,
        Speed = Speed,
        MeleeAccuracy = MeleeAccuracy,
        RangedAccuracy = RangedAccuracy,
        Dodge = Dodge,
        BaseDamage = BaseDamage,
        MaxAp = MaxAp,
        Abilities = Abilities.Select(a => a.Copy()).ToList(),
        ConditionResist = ConditionResist,
        OpportunityAttacks = OpportunityAttacks ? null : false,
        VisionRange = VisionRange,
        Perception = Perception == 0 ? null : Perception,
        // Stored only when there are some, so ordinary rows stay as they were.
        LeyAffinities = Affinities.Count == 0 ? null : Affinities.Select(a => a.Copy()).ToList(),
        Stamina = Stamina?.Copy(),
    };
}

/// <summary>
/// Loads and validates the combat profile presets once. A broken file stops startup with a message
/// naming the profile, like <see cref="QuickBattle.BattlePresetCatalog"/>.
/// </summary>
public sealed class CombatProfileCatalog
{
    /// <summary>Profile for a character that hasn't picked one (or picked one that no longer exists).</summary>
    public const string DefaultPartyId = "skirmisher";
    /// <summary>Profile for a GM-added monster when none is chosen.</summary>
    public const string DefaultEnemyId = "grunt";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Allowed range for a profile's (or preset override's) AP per round.</summary>
    public const int MinAp = 1, MaxApLimit = 10;

    /// <summary>Allowed range for <c>conditionResist</c> (a percentage).</summary>
    public const int MaxConditionResist = 100;

    /// <summary>Smallest allowed <c>visionRange</c> (a profile's or a preset override's); the largest is
    /// <see cref="RulesConfig.MaxVisionRange"/>.</summary>
    public const int MinVision = 1;

    /// <summary>Largest allowed <c>perception</c> (3C.3, SPRINT_3C H7); the smallest is 0.</summary>
    public const int MaxPerception = 10;

    private readonly Dictionary<string, CombatProfileDefinition> _byId;

    /// <param name="abilities">Where the profiles' ability ids are looked up (3B.3). Null: no abilities exist.</param>
    /// <param name="affinities">Where the profiles' ley affinity ids are looked up (3M.5). Null: no affinities exist.</param>
    /// <param name="classes">The classes characters and battle presets can be built from (H2.1). Null: none.</param>
    public CombatProfileCatalog(
        IReadOnlyList<CombatProfileDefinition> profiles, AbilityCatalog? abilities = null, AffinityCatalog? affinities = null,
        ClassCatalog? classes = null)
    {
        Abilities = abilities ?? AbilityCatalog.Empty;
        Affinities = affinities ?? AffinityCatalog.Empty;
        Classes = classes ?? ClassCatalog.Empty;
        // An upgrade only comes from a class's levels (H2.1, SPRINT_H2_1 K4), never a profile's loadout.
        foreach (var p in profiles)
            if ((p.AbilityIds ?? []).FirstOrDefault(id => Abilities.BaseOf(id) is not null) is { } upgrade)
                throw new InvalidDataException($"Combat profiles: {p.Id}: '{upgrade}' is an upgrade (of '{Abilities.BaseOf(upgrade)}'); profiles list base abilities");
        // Resolve each loadout once; every snapshot copies these definitions.
        profiles = profiles.Select(p => p with
        {
            Abilities = Abilities.Resolve(p.AbilityIds ?? [],
                message => new InvalidDataException($"Combat profiles: {p.Id}: {message}")),
            Affinities = Affinities.Resolve(p.AffinityIds,
                message => new InvalidDataException($"Combat profiles: {p.Id}: {message}")),
        }).ToList();

        _byId = new Dictionary<string, CombatProfileDefinition>(StringComparer.Ordinal);
        foreach (var p in profiles)
            if (!_byId.TryAdd(p.Id, p))
                throw new InvalidDataException($"Two combat profiles use the id '{p.Id}'.");
        foreach (var required in new[] { DefaultPartyId, DefaultEnemyId })
            if (!_byId.ContainsKey(required))
                throw new InvalidDataException($"Combat profiles: the default profile '{required}' is missing.");
        All = profiles;
    }

    public static CombatProfileCatalog FromFile(string path, AbilityCatalog? abilities = null, AffinityCatalog? affinities = null) =>
        new(Load(path), abilities, affinities);

    /// <summary>The shipped profiles, with their abilities from <c>Abilities/abilities.json</c> and their ley affinities from
    /// <c>Ley/affinities.json</c>.</summary>
    /// <remarks>Also loads the classes (H2.1, SPRINT_H2_1 K1), which need the abilities, affinities and traits.</remarks>
    public static CombatProfileCatalog FromAppDirectory()
    {
        var abilities = AbilityCatalog.FromAppDirectory();
        var affinities = AffinityCatalog.FromAppDirectory();
        var classes = ClassCatalog.FromFile(Path.Combine(AppContext.BaseDirectory, "Classes", "classes.json"), abilities, affinities,
            TraitCatalog.FromAppDirectory());
        return new(Load(Path.Combine(AppContext.BaseDirectory, "CombatProfiles", "profiles.json")), abilities, affinities, classes);
    }

    /// <summary>The ability catalog loadouts come from (battle presets use it for their overrides).</summary>
    public AbilityCatalog Abilities { get; }

    /// <summary>The ley affinity catalog profiles' affinities come from (battle presets use it for their overrides).</summary>
    public AffinityCatalog Affinities { get; }

    /// <summary>The class catalog (H2.1): characters and class-based battle presets are built from it.</summary>
    public ClassCatalog Classes { get; }

    /// <summary>Profiles in file order.</summary>
    public IReadOnlyList<CombatProfileDefinition> All { get; }

    public CombatProfileDefinition? Find(string? id) => id is null ? null : _byId.GetValueOrDefault(id);

    public CombatProfileDefinition DefaultParty => _byId[DefaultPartyId];
    public CombatProfileDefinition DefaultEnemy => _byId[DefaultEnemyId];

    // ----- Loading & validation -----

    internal static List<CombatProfileDefinition> Load(string path)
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
            throw new InvalidDataException($"Combat profiles {file}: invalid JSON ({ex.Message})", ex);
        }

        if (dto.Profiles is not { Count: > 0 })
            throw new InvalidDataException($"Combat profiles {file}: 'profiles' must list at least one profile");

        return dto.Profiles.Select(p => Validate(p, file)).ToList();
    }

    private static CombatProfileDefinition Validate(ProfileDto p, string file)
    {
        var who = string.IsNullOrWhiteSpace(p.Id) ? "a profile" : p.Id;
        string Fail(string message) => throw new InvalidDataException($"Combat profiles {file}: {who}: {message}");

        if (string.IsNullOrWhiteSpace(p.Id)) Fail("'id' is required");
        if (string.IsNullOrWhiteSpace(p.Name)) Fail("'name' is required");
        var side = p.Side?.Trim().ToLowerInvariant() ?? "any";
        if (side is not ("party" or "enemy" or "any")) Fail("'side' must be \"party\", \"enemy\" or \"any\"");
        if (p.Hp is not > 0) Fail("'hp' must be at least 1");
        if (p.Move is not > 0) Fail("'move' must be at least 1");
        if (p.Speed is null) Fail("'speed' is required");
        if (p.Dodge is null) Fail("'dodge' is required");
        try { DamageDie.Parse(p.Damage ?? ""); }
        catch (FormatException) { Fail("'damage' must be a die like \"d6\""); }
        if (p.Ap is < MinAp or > MaxApLimit) Fail($"'ap' must be between {MinAp} and {MaxApLimit}");
        if (p.ConditionResist is < 0 or > MaxConditionResist) Fail($"'conditionResist' must be between 0 and {MaxConditionResist}");
        if (p.VisionRange is < MinVision or > RulesConfig.MaxVisionRange)
            Fail($"'visionRange' must be between {MinVision} and {RulesConfig.MaxVisionRange}");
        if (p.Perception is < 0 or > MaxPerception) Fail($"'perception' must be between 0 and {MaxPerception}");

        return new CombatProfileDefinition(
            p.Id!.Trim(), p.Name!.Trim(), p.Description?.Trim() ?? "", side,
            p.Hp!.Value, p.Move!.Value, p.Speed!.Value,
            p.MeleeAccuracy ?? 0, p.RangedAccuracy ?? 0, p.Dodge!.Value, p.Damage!.Trim(),
            p.Ap ?? CombatProfile.DefaultMaxAp,
            p.Abilities?.Select(id => id.Trim()).ToList() ?? [])
        {
            ConditionResist = p.ConditionResist ?? 0,
            OpportunityAttacks = p.OpportunityAttacks ?? true,
            VisionRange = p.VisionRange ?? RulesConfig.DefaultVisionRange,
            Perception = p.Perception ?? 0,
            AffinityIds = p.LeyAffinities?.Select(id => id.Trim()).ToList() ?? [],
            Stamina = p.Stamina?.ToValues(Fail),
        };
    }

    private sealed class FileDto
    {
        public List<ProfileDto>? Profiles { get; set; }
    }

    private sealed class ProfileDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public string? Side { get; set; }
        public int? Hp { get; set; }
        public int? Move { get; set; }
        public int? Speed { get; set; }
        public int? MeleeAccuracy { get; set; }
        public int? RangedAccuracy { get; set; }
        public int? Dodge { get; set; }
        public string? Damage { get; set; }
        public int? Ap { get; set; }
        public List<string>? Abilities { get; set; }
        public int? ConditionResist { get; set; }
        public bool? OpportunityAttacks { get; set; }
        public int? VisionRange { get; set; }
        public int? Perception { get; set; }
        public List<string>? LeyAffinities { get; set; }
        public StaminaFile? Stamina { get; set; }
    }
}

/// <summary>Maps stored profile values to the rules engine and to wire DTOs.</summary>
internal static class CombatProfileMapping
{
    /// <summary>Rows from before 3B.1 have no profile: they get the 3A placeholder values.</summary>
    /// <param name="combatantType">"player" or "monster": decides <see cref="CanBeDowned"/> unless the values override it.</param>
    public static CombatProfile ToRules(CombatProfileValues? v, string combatantType = "monster") => (v is null
        ? CombatProfile.Default
        : new CombatProfile(v.MaxHp, v.MovementRange, v.Speed, v.MeleeAccuracy, v.RangedAccuracy, v.Dodge,
            DamageDie.Parse(v.BaseDamage), MaxAp(v))) with
        {
            CanBeDowned = CanBeDowned(v, combatantType),
            Abilities = v?.Abilities?.Select(AbilityMapping.ToRules).ToList() ?? [],
            ConditionResist = ConditionResist(v),
            OpportunityAttacks = OpportunityAttacks(v),
            VisionRange = VisionRange(v),
            Perception = Perception(v),
            Affinities = v?.LeyAffinities?.Select(AffinityMapping.ToRules).ToList() ?? [],
            AlwaysOn = AlwaysOn(v),
            ApCostOverrides = ApCostOverrides(v),
            ChannelingPowerBonus = v?.ChannelingPowerBonus ?? 0,
            AmbushAccuracyBonus = v?.AmbushAccuracyBonus ?? 0,
            AmbushDamageBonus = v?.AmbushDamageBonus ?? 0,
            Stamina = v?.Stamina is { } stamina ? StaminaFile.ToRules(stamina) : null,
        };

    /// <summary>
    /// The trait hook's AP costs (SPRINT_H2_1 T6), by rules action type. A stored type the engine doesn't know (or
    /// "ability") is skipped: the catalog refuses them, so only a hand-edited row could hold one.
    /// </summary>
    public static IReadOnlyDictionary<ActionType, int> ApCostOverrides(CombatProfileValues? v)
    {
        var result = new Dictionary<ActionType, int>();
        foreach (var c in v?.ApCosts ?? [])
            if (Services.RulesWireMapping.ParseActionType(c.Type) is { } type && type != ActionType.Ability)
                result[type] = c.Ap;
        return result;
    }

    /// <summary>
    /// The always-on traits (H2.1, SPRINT_H2_1 T3): stored traits with modifiers (profile-modifier traits are already in the
    /// numbers). Rows from before H2.1 have none.
    /// </summary>
    public static IReadOnlyList<TraitModifier> AlwaysOn(CombatProfileValues? v) =>
        v?.Traits?.Where(t => t.Modifiers is not null)
            .Select(t => new TraitModifier(t.Id, t.Name, ConditionMapping.ToRules(t.Modifiers!), Gate(t.Gate))).ToList() ?? [];

    /// <summary>A stored trait gate (SPRINT_H2_1 T3): "below_half_hp", else always.</summary>
    public static TraitGate Gate(string? gate) => gate == TraitGates.BelowHalfHp ? TraitGate.BelowHalfHp : TraitGate.Always;

    /// <summary>Rows from before 3B.6 have no OpportunityAttacks: they make them.</summary>
    public static bool OpportunityAttacks(CombatProfileValues? v) => v?.OpportunityAttacks ?? true;

    /// <summary>Rows from before 3C have no VisionRange: the default 8.</summary>
    public static int VisionRange(CombatProfileValues? v) => v?.VisionRange ?? RulesConfig.DefaultVisionRange;

    /// <summary>Rows from before 3C.3 (and rows with none) have no Perception: 0.</summary>
    public static int Perception(CombatProfileValues? v) => v?.Perception ?? 0;

    /// <summary>Rows from before 3B.4 PR 2 have no ConditionResist: 0.</summary>
    public static int ConditionResist(CombatProfileValues? v) => v?.ConditionResist ?? 0;

    /// <summary>
    /// Goes Downed at 0 HP instead of dying (3B.5): party combatants do and monsters don't, unless
    /// the stored values (from a battle preset's "downs") say otherwise.
    /// </summary>
    public static bool CanBeDowned(CombatProfileValues? v, string combatantType) =>
        v?.CanBeDowned ?? combatantType == "player";

    public static int MaxHp(CombatProfileValues? v) => v?.MaxHp ?? CombatProfile.Default.MaxHp;
    public static int MovementRange(CombatProfileValues? v) => v?.MovementRange ?? CombatProfile.Default.MovementRange;
    /// <summary>Rows from before 3B.2 have no MaxAp: they get the default.</summary>
    public static int MaxAp(CombatProfileValues? v) => v?.MaxAp ?? CombatProfile.DefaultMaxAp;
}
