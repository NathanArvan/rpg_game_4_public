namespace RpgGame.Domain.Entities;

/// <summary>
/// A combatant's stamina values (stamina prototype, SPRINT_STAMINA_PROTOTYPE T2, P2), nested in <see cref="CombatProfileValues"/>.
/// Read only when the battle is played with the stamina rules.
/// </summary>
public class StaminaValues
{
    public int Max { get; set; }
    /// <summary>Replaces Dodge: an attack at or over it is a clean hit.</summary>
    public int Defence { get; set; }
    /// <summary>"dodge" or "block".</summary>
    public string Kind { get; set; } = "dodge";
    public int DodgeCost { get; set; } = 2;
    public int BlockValue { get; set; }
    /// <summary>The block also works against ranged attacks (a shield).</summary>
    public bool BlocksRanged { get; set; }
    public int Poise { get; set; }
    public int Armour { get; set; }
    public int Impact { get; set; } = 2;

    public StaminaValues Copy() => (StaminaValues)MemberwiseClone();
}

/// <summary>An ability's own stamina values (SPRINT_STAMINA_PROTOTYPE T3); null fields are worked out by the rules.</summary>
public class AbilityStaminaValues
{
    public int? Cost { get; set; }
    public int? Impact { get; set; }
    /// <summary>Condition ids it doesn't apply with the stamina rules.</summary>
    public List<string> SkipConditions { get; set; } = [];

    public AbilityStaminaValues Copy() => new() { Cost = Cost, Impact = Impact, SkipConditions = [.. SkipConditions] };
}
