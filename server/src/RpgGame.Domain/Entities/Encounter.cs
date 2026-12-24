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
    /// <summary>
    /// Fog of war (Phase 3C, SPRINT_3C V5): each player is sent only what their characters see. Off: everyone sees
    /// everything, as before 3C.
    /// </summary>
    public bool FogOfWar { get; set; }
    /// <summary>
    /// How allies share what they see in a fogged encounter (Phase 3C.2, SPRINT_3C S1): "shared" (every player sees what any
    /// party member sees) or "callout" (each player sees through their own characters, plus what allies Call Out).
    /// </summary>
    public string IntelSharing { get; set; } = IntelSharingModes.Shared;
    /// <summary>The Quick Battle preset it came from (H2.2b), or null for a GM's encounter.</summary>
    public string? PresetId { get; set; }
    /// <summary>
    /// A hash of how the battle started (combatants, HP, positions, map; SPRINT_H2_2B P5), set when round 1 resolves: battles
    /// with the same hash were the same fight on paper. Null on encounters from before H2.2b.
    /// </summary>
    public string? SetupHash { get; set; }
    public GameSession GameSession { get; set; } = null!;
    public ICollection<EncounterCombatant> Combatants { get; set; } = [];
}

/// <summary>The intel sharing modes of a fogged encounter (Phase 3C.2, SPRINT_3C S1).</summary>
public static class IntelSharingModes
{
    /// <summary>Every party viewer sees what any party member sees (the default).</summary>
    public const string Shared = "shared";

    /// <summary>Each player sees through their own characters, plus what allies report with a Call Out.</summary>
    public const string CallOut = "callout";

    public static bool IsValid(string? mode) => mode is Shared or CallOut;
}
