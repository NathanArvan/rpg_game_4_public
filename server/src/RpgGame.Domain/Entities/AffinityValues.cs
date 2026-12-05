namespace RpgGame.Domain.Entities;

/// <summary>
/// A ley affinity (3M.5, docs/design/LEY_LINES.md §5), as loaded from <c>Ley/affinities.json</c>: what Channeling a ley
/// cell does for a combatant, per point of power. Copied into each combat profile that lists it.
/// </summary>
public class AffinityValues
{
    /// <summary>Catalog key, e.g. "ravager".</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Condition modifiers per power (accuracy, dodge, attackKind, damageDealt, damageTaken, movement, ap, periodic).</summary>
    public ModifierValues PerPower { get; set; } = new();
    /// <summary>Rounds off the cooldown of an ability used while Channeling, per power (total capped at 2, min 1).</summary>
    public int CooldownReduction { get; set; }
    /// <summary>Healing added to each heal effect while Channeling, per power.</summary>
    public int HealingDone { get; set; }

    public AffinityValues Copy() => new()
    {
        Id = Id, Name = Name, Description = Description, PerPower = PerPower.Copy(),
        CooldownReduction = CooldownReduction, HealingDone = HealingDone,
    };
}
