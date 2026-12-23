namespace RpgGame.Domain.Entities;

/// <summary>
/// One class trait of a combatant (H2.1, docs/roadmap/SPRINT_H2_1.md T4), copied from the trait catalog when its profile was
/// built. Stored inside <see cref="CombatProfileValues"/> (JSON). A profile-modifier trait (kind 1) is already folded into
/// the profile's numbers and is listed only so tooltips can show it (<see cref="Modifiers"/> null); an always-on trait
/// (kind 2) carries its modifiers, which the rules engine applies as a derived condition. A rule-hook trait (kind 3) is
/// listed the same way; its hook values are on the profile itself (<see cref="CombatProfileValues.ApCosts"/>, …).
/// </summary>
public class TraitValues
{
    /// <summary>Catalog key, e.g. "last_stand".</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>What it does, in the words tooltips show.</summary>
    public string Description { get; set; } = "";
    /// <summary>Always-on modifiers (accuracy, dodge, attackKind, damageDealt, damageTaken); null for a profile-modifier trait.</summary>
    public ModifierValues? Modifiers { get; set; }
    /// <summary>When the modifiers apply: "always", or "below_half_hp" (Bloodlust, SPRINT_H2_1 T3).</summary>
    public string Gate { get; set; } = "always";

    public TraitValues Copy() => new()
    {
        Id = Id, Name = Name, Description = Description, Modifiers = Modifiers?.Copy(), Gate = Gate,
    };
}
