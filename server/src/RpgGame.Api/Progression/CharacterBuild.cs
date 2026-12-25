using RpgGame.Api.Classes;
using RpgGame.Domain.Entities;

namespace RpgGame.Api.Progression;

/// <summary>One class a character has levels in (SPRINT_H2_1 K3). One entry until multiclassing (CP10, Q4).</summary>
/// <param name="Choices">Level → option id (an ability id, <c>trait:&lt;id&gt;</c> or <c>affinity:&lt;id&gt;</c>). A level
/// left out takes its first option (CP13's default).</param>
public sealed record ClassEntry(string ClassId, int Level, IReadOnlyDictionary<int, string> Choices);

/// <summary>Everything a combat profile is built from (K3): the class entries and the injuries (0–3, CP14). Equipment: H2.3.</summary>
public sealed record BuildInput(IReadOnlyList<ClassEntry> Classes, int Injuries = 0)
{
    /// <summary>One class at a level with these choices (none: the defaults), uninjured.</summary>
    public static BuildInput Of(string classId, int level, IReadOnlyDictionary<int, string>? choices = null, int injuries = 0) =>
        new([new ClassEntry(classId, level, choices ?? new Dictionary<int, string>())], injuries);
}

/// <summary>A class entry that can't be built: an unknown class, a level out of range or a bad choice. The message names it.</summary>
public sealed class CharacterBuildException(string message) : Exception(message);

/// <summary>
/// Builds a character's combat profile from its class, level and choices (H2.1, SPRINT_H2_1 K3; CLASSES_AND_PROGRESSION.md
/// CP10). Pure: the same input always gives the same profile. The rules engine never learns about classes: it only sees the
/// result, snapshotted on the combatant like any profile.
/// </summary>
internal static class CharacterBuild
{
    /// <summary>Most injuries a character can carry (CP14): −30% max HP.</summary>
    public const int MaxInjuries = 3;

    /// <summary>
    /// The profile, in CP10's order: base → perLevel × (level − 1) → each level's gain → choices (abilities added, an upgrade
    /// replacing its base in its slot, traits and a second affinity added) → kind-1 traits (and kind-3 hooks) → (equipment,
    /// H2.3) → injuries.
    /// </summary>
    /// <exception cref="CharacterBuildException">An unknown class, a level outside 1–10, too many injuries or a bad choice.</exception>
    public static CombatProfileValues Build(BuildInput input, ClassCatalog classes)
    {
        if (input.Classes.Count != 1)
            throw new CharacterBuildException("A character has exactly one class (multiclassing comes later).");
        if (input.Injuries is < 0 or > MaxInjuries)
            throw new CharacterBuildException($"Injuries must be between 0 and {MaxInjuries} (got {input.Injuries}).");
        var entry = input.Classes[0];
        var c = classes.Find(entry.ClassId) ?? throw new CharacterBuildException($"Unknown class '{entry.ClassId}'.");
        if (entry.Level is < ClassCatalog.MinLevel or > ClassCatalog.MaxLevel)
            throw new CharacterBuildException($"{c.Name}: level must be between {ClassCatalog.MinLevel} and {ClassCatalog.MaxLevel} (got {entry.Level}).");
        string Fail(string message) => throw new CharacterBuildException($"{c.Name} {entry.Level}: {message}");

        foreach (var (level, option) in entry.Choices)
        {
            if (level > entry.Level) Fail($"a choice for level {level} ('{option}'), above the character's level");
            if (level < 2 || c.Level(level).Choice.Count == 0) Fail($"level {level} has no choice (got '{option}')");
            if (!c.Level(level).Choice.Contains(option))
                Fail($"level {level} doesn't offer '{option}' (it offers {string.Join(", ", c.Level(level).Choice)})");
        }

        // 1. base
        var v = new CombatProfileValues
        {
            ProfileId = c.Id,
            ProfileName = $"{c.Name} {entry.Level}",
            BaseDamage = c.BaseDamage,
            MaxAp = 0,
            VisionRange = 0,
            Perception = 0,
            ConditionResist = 0,
        };
        foreach (var (field, amount) in c.Base) ProfileFields.Add(v, field, amount);
        v.Stamina = c.Stamina?.Copy(); // after the base Dodge: from here on, Dodge gains raise Defence too
        // 2. growth
        foreach (var (field, amount) in c.PerLevel) ProfileFields.Add(v, field, amount * (entry.Level - 1));

        var abilities = new List<string>(c.Abilities);
        var traits = new List<string>(c.Traits);
        var affinities = new List<string>(c.LeyAffinities);
        void AddAbility(string id, int level)
        {
            // An upgrade takes its base's slot, so the ability bar doesn't reshuffle (K3).
            int slot = abilities.FindIndex(a => classes.Abilities.Replaces(id, a));
            if (slot >= 0) abilities[slot] = id;
            else if (classes.Abilities.BaseOf(id) is { } b) Fail($"level {level}: '{id}' upgrades '{b}', which this character doesn't have");
            else if (!abilities.Contains(id)) abilities.Add(id);
        }

        // 3–4. each level's gain, then its choice (missing: the first option)
        for (int level = 2; level <= entry.Level; level++)
        {
            var l = c.Level(level);
            foreach (var (field, amount) in l.Gain) ProfileFields.Add(v, field, amount);
            foreach (var id in l.GainAbilities) AddAbility(id, level);
            foreach (var id in l.GainTraits) if (!traits.Contains(id)) traits.Add(id);
            if (l.Choice.Count == 0) continue;
            var option = ChoiceOption.Parse(entry.Choices.GetValueOrDefault(level) ?? l.Choice[0])!.Value;
            switch (option.Kind)
            {
                case ChoiceKind.Ability: AddAbility(option.Id, level); break;
                case ChoiceKind.Trait: if (!traits.Contains(option.Id)) traits.Add(option.Id); break;
                case ChoiceKind.Affinity: if (!affinities.Contains(option.Id)) affinities.Add(option.Id); break;
            }
        }

        // 5. kind-1 traits
        var traitDefinitions = traits.Select(id => classes.Traits.Find(id) ?? throw new CharacterBuildException($"Unknown trait '{id}'.")).ToList();
        foreach (var t in traitDefinitions)
        {
            foreach (var (field, amount) in t.Profile) ProfileFields.Add(v, field, amount);
            foreach (var (field, amount) in t.ProfilePerLevel) ProfileFields.Add(v, field, amount * (entry.Level - 1));
        }

        // (kind 3) rule hooks: typed values on the profile (SPRINT_H2_1 T5). Costs take the lowest, bonuses add up.
        var apCosts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var hook in traitDefinitions.Select(t => t.Hook).OfType<TraitHook>())
        {
            foreach (var (type, ap) in hook.ApCosts)
                apCosts[type] = apCosts.TryGetValue(type, out var had) ? Math.Min(had, ap) : ap;
            v.ChannelingPowerBonus = Plus(v.ChannelingPowerBonus, hook.ChannelingPowerBonus);
            v.AmbushAccuracyBonus = Plus(v.AmbushAccuracyBonus, hook.AmbushAccuracy);
            v.AmbushDamageBonus = Plus(v.AmbushDamageBonus, hook.AmbushDamage);
        }
        v.ApCosts = apCosts.Count == 0 ? null
            : apCosts.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => new ApCostValues { Type = c.Key, Ap = c.Value }).ToList();

        // 6. equipment (H2.3)

        // 7. injuries: −10% of the uninjured max HP each, rounded down, at least 1 (CP14)
        v.MaxHp = Math.Max(1, v.MaxHp - input.Injuries * InjuryHp(v.MaxHp));

        v.Abilities = classes.Abilities.Resolve(abilities, m => new CharacterBuildException($"{c.Name}: {m}"));
        var leyAffinities = classes.Affinities.Resolve(affinities, m => new CharacterBuildException($"{c.Name}: {m}"));
        v.LeyAffinities = leyAffinities.Count == 0 ? null : leyAffinities;
        v.Traits = traitDefinitions.Count == 0 ? null : traitDefinitions.Select(t => t.ToValues()).ToList();
        // Stored like a profile snapshot: zeros that profiles leave out stay out.
        if (v.Perception == 0) v.Perception = null;
        return v;
    }

    /// <summary>A stored hook bonus plus more: null stays null while nothing has been added (stored only when set).</summary>
    private static int? Plus(int? have, int add) => add == 0 ? have : (have ?? 0) + add;

    /// <summary>A persistent character's profile (SPRINT_H2_1 P4): its class, level, choices and injuries.</summary>
    /// <exception cref="CharacterBuildException">The stored class, level, choices or injuries can't be built.</exception>
    public static CombatProfileValues For(Character character, ClassCatalog classes) =>
        Build(BuildInput.Of(character.ClassId, character.Level, character.Choices, character.Injuries), classes);

    /// <summary>
    /// The HP a character has now, against its built max (SPRINT_H2_1 P1, P4): <c>null</c> is full, and a stored number is
    /// capped at the max (a level or injury change can't leave it above) and is at least 1 (CP14: they come back up with 1).
    /// </summary>
    public static int CurrentHp(int? storedHp, int maxHp) => storedHp is { } hp ? Math.Clamp(hp, 1, maxHp) : maxHp;

    /// <summary>Max HP one injury takes off (CP14): 10% of the uninjured value, rounded down, at least 1.</summary>
    public static int InjuryHp(int uninjuredMaxHp) => Math.Max(1, uninjuredMaxHp / 10);
}
