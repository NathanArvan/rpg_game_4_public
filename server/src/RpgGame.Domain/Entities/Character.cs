namespace RpgGame.Domain.Entities;

/// <summary>
/// A player's persistent character (H2.1, SPRINT_H2_1 P1): a class at a level, the choices made on the way, and what
/// battles have left on it (HP and injuries). Its combat profile is never stored: it's built from these by
/// <c>CharacterBuild</c> whenever it's needed, so max HP is always derived.
/// </summary>
public class Character
{
    public Guid Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;

    /// <summary>The class id (<c>Classes/classes.json</c>). Never changes (Q8).</summary>
    public string ClassId { get; set; } = "vanguard";

    /// <summary>The class level, 1–10.</summary>
    public int Level { get; set; } = 1;

    /// <summary>Experience (used from H2.5).</summary>
    public int Xp { get; set; }

    /// <summary>Level → option id (an ability id, <c>trait:&lt;id&gt;</c> or <c>affinity:&lt;id&gt;</c>). A level left
    /// out takes its first option.</summary>
    public Dictionary<int, string> Choices { get; set; } = new();

    /// <summary>Injuries carried (0–3, CP14): each takes 10% off max HP until a rest.</summary>
    public int Injuries { get; set; }

    /// <summary>HP left after the last battle; <c>null</c> = full (the built max HP).</summary>
    public int? CurrentHp { get; set; }
}
