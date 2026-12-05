namespace RpgGame.Domain.Entities;

public enum EncounterStatus { Active, Ended }

public class Encounter
{
    public Guid Id { get; set; }
    public Guid GameSessionId { get; set; }
    public EncounterStatus Status { get; set; } = EncounterStatus.Active;
    public int RoundNumber { get; set; } = 1;
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    /// <summary>The map file the encounter is fought on (3M.2), or null for a blank map. The map itself is snapshotted in Redis.</summary>
    public string? MapId { get; set; }
    public GameSession GameSession { get; set; } = null!;
    public ICollection<EncounterCombatant> Combatants { get; set; } = [];
}
