using RpgGame.Api.Conditions;
using RpgGame.Domain.Entities;
using RpgGame.Rules;
using System.Text.Json;

namespace RpgGame.Api.Ley;

/// <summary>
/// Loads and validates the ley affinities in <c>Ley/affinities.json</c> once (3M.5, SPRINT_3M M17). A broken file stops
/// startup with a message naming the affinity, like <see cref="ConditionCatalog"/>. Loaded before
/// <see cref="CombatProfiles.CombatProfileCatalog"/>, whose profiles list affinities by id; each combatant stores full copies.
/// </summary>
public sealed class AffinityCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Most a single affinity may take off a cooldown or add to a heal, per power.</summary>
    public const int MaxPerPower = 5;

    private readonly Dictionary<string, AffinityValues> _byId;

    public AffinityCatalog(IReadOnlyList<AffinityValues> affinities)
    {
        _byId = new Dictionary<string, AffinityValues>(StringComparer.Ordinal);
        foreach (var a in affinities)
            if (!_byId.TryAdd(a.Id, a))
                throw new InvalidDataException($"Two ley affinities use the id '{a.Id}'.");
        All = affinities;
    }

    public static AffinityCatalog Empty { get; } = new([]);

    public static AffinityCatalog FromFile(string path) => new(Load(path));

    /// <summary>The shipped affinities.</summary>
    public static AffinityCatalog FromAppDirectory() =>
        FromFile(Path.Combine(AppContext.BaseDirectory, "Ley", "affinities.json"));

    /// <summary>Affinities in file order.</summary>
    public IReadOnlyList<AffinityValues> All { get; }

    public AffinityValues? Find(string? id) => id is null ? null : _byId.GetValueOrDefault(id);

    /// <summary>
    /// Fresh copies of the named affinities, for a profile. <paramref name="fail"/> is called with a message for an unknown
    /// or repeated id (it should throw).
    /// </summary>
    public List<AffinityValues> Resolve(IEnumerable<string> ids, Func<string, Exception> fail)
    {
        var list = ids.ToList();
        if (list.GroupBy(id => id).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw fail($"ley affinity '{twice.Key}' is listed twice");
        return list.Select(id => Find(id)?.Copy() ?? throw fail($"unknown ley affinity '{id}'")).ToList();
    }

    // ----- Loading & validation -----

    internal static List<AffinityValues> Load(string path)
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
            throw new InvalidDataException($"Ley affinities {file}: invalid JSON ({ex.Message})", ex);
        }

        return (dto.Affinities ?? []).Select(a => Validate(a, file)).ToList();
    }

    private static AffinityValues Validate(AffinityDto a, string file)
    {
        var who = string.IsNullOrWhiteSpace(a.Id) ? "an affinity" : a.Id;
        string Fail(string message) => throw new InvalidDataException($"Ley affinities {file}: {who}: {message}");

        if (string.IsNullOrWhiteSpace(a.Id)) Fail("'id' is required");
        if (string.IsNullOrWhiteSpace(a.Name)) Fail("'name' is required");
        var p = a.PerPower ?? throw new InvalidDataException($"Ley affinities {file}: {who}: 'perPower' is required");
        var modifiers = ConditionCatalog.ValidateModifiers(p, Fail, "perPower");
        if (modifiers.Blocks.Count > 0) Fail("perPower can't 'block' anything");
        if (p.CooldownReduction is < 0 or > MaxPerPower) Fail($"perPower 'cooldownReduction' must be between 0 and {MaxPerPower}");
        if (p.HealingDone is < 0 or > MaxPerPower) Fail($"perPower 'healingDone' must be between 0 and {MaxPerPower}");
        if (modifiers is { Accuracy: 0, Dodge: 0, DamageDealt: 0, DamageTaken: null, Movement: 0, Ap: 0, Periodic: null }
            && (p.CooldownReduction ?? 0) == 0 && (p.HealingDone ?? 0) == 0)
            Fail("'perPower' must change something");

        return new AffinityValues
        {
            Id = a.Id!.Trim(),
            Name = a.Name!.Trim(),
            Description = a.Description?.Trim() ?? "",
            PerPower = modifiers,
            CooldownReduction = p.CooldownReduction ?? 0,
            HealingDone = p.HealingDone ?? 0,
        };
    }

    private sealed class FileDto
    {
        public List<AffinityDto>? Affinities { get; set; }
    }

    private sealed class AffinityDto
    {
        public string? Id { get; set; }
        public string? Name { get; set; }
        public string? Description { get; set; }
        public ConditionCatalog.ModifiersDto? PerPower { get; set; }
    }
}

/// <summary>Maps stored affinity values to the rules engine.</summary>
internal static class AffinityMapping
{
    public static AffinityDefinition ToRules(AffinityValues a) =>
        new(a.Id, a.Name, a.Description, ConditionMapping.ToRules(a.PerPower), a.CooldownReduction, a.HealingDone);
}
