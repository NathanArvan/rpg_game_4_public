namespace RpgGame.Domain.Entities;

/// <summary>
/// One basic action whose AP cost differs for a combatant (H2.1, docs/roadmap/SPRINT_H2_1.md T5, T6): a trait hook such as
/// Field Medic's 1-AP Stabilize. Stored inside <see cref="CombatProfileValues"/> (JSON).
/// </summary>
public class ApCostValues
{
    /// <summary>The action's wire type: "stabilize", "disengage", "move", … (never "ability": abilities carry their own cost).</summary>
    public string Type { get; set; } = "";
    public int Ap { get; set; }

    public ApCostValues Copy() => new() { Type = Type, Ap = Ap };
}
