namespace RpgGame.Rules;

// Always-on trait modifiers (H2.1, docs/roadmap/SPRINT_H2_1.md T3; CLASSES_AND_PROGRESSION.md CP7 kind 2). A class trait
// such as Last Stand ("−1 damage taken") is a condition-style modifier that never ends. Like Channeling, it reaches
// ConditionMath as a derived, never-stored condition, and its share of each roll is reported on its own so the feed can
// name it. The engine never learns what a class is: a trait is only a name and its modifiers on the profile.

/// <summary>When an always-on modifier applies (SPRINT_H2_1 T3). Later hooks add gates here (Executioner: the target below half).</summary>
public enum TraitGate
{
    /// <summary>All the time.</summary>
    Always,

    /// <summary>
    /// While its owner is below half its max HP: HP × 2 &lt; max HP (SPRINT_H2_1 T3, Bloodlust). Read from live HP when the
    /// modifier is needed (an attack: before the tick's netting, the same moment hit chances are read).
    /// </summary>
    BelowHalfHp,
}

/// <summary>
/// One always-on trait on a combat profile (SPRINT_H2_1 T3): its id and name (for the feed) and condition-style modifiers.
/// Only accuracy, dodge, damage dealt and damage taken are allowed (the catalog refuses the rest: budget changes are folded
/// into the profile instead, and a permanent block or periodic effect isn't a trait).
/// </summary>
public sealed record TraitModifier(string Id, string Name, Modifiers Modifiers, TraitGate Gate = TraitGate.Always);

/// <summary>
/// Always-on traits (SPRINT_H2_1 T3): the only place that turns a profile's <see cref="CombatProfile.AlwaysOn"/> into the
/// derived conditions <see cref="ConditionMath"/> reads. Pure.
/// </summary>
public static class Traits
{
    /// <summary>Id of every derived trait condition (never stored, refreshed, resisted, cleared or expired).</summary>
    public const string ConditionId = "trait";

    /// <summary>
    /// The derived trait conditions of a combatant with this profile at <paramref name="hp"/> HP: one per trait whose gate is
    /// open, so each keeps its own attack-kind filter, named after the trait. Empty without always-on traits.
    /// </summary>
    public static IReadOnlyList<ActiveCondition> Conditions(CombatProfile profile, int hp)
    {
        if (profile.AlwaysOn.Count == 0) return [];
        return profile.AlwaysOn
            .Where(t => IsOpen(t.Gate, profile, hp))
            .Select(t => new ActiveCondition(
                new ConditionDefinition(ConditionId, t.Name, Harmful: false, Tags: [], t.Modifiers), RoundsLeft: 0))
            .ToList();
    }

    /// <summary>How the feed names traits that changed a number (T4): the trait's name when one did, "traits" when several.</summary>
    public static string? Label(IEnumerable<ActiveCondition> contributing)
    {
        var names = contributing.Select(c => c.Definition.Name).Distinct().ToList();
        return names.Count switch { 0 => null, 1 => names[0], _ => "traits" };
    }

    private static bool IsOpen(TraitGate gate, CombatProfile profile, int hp) => gate switch
    {
        TraitGate.BelowHalfHp => hp * 2 < profile.MaxHp,
        _ => true,
    };
}
