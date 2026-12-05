namespace RpgGame.Api.Models;

public record PlayerEntry(string DisplayName, string CharacterId);
public record CombatantRef(string Id, string UserId, string CombatantType = "player", bool IsAiControlled = false);

/// <summary>A monster staged in the lobby before the encounter starts.</summary>
/// <param name="Profile">Combat profile id; null (entries from before 3B.1) means the default enemy profile.</param>
public record PendingMonster(string Name, bool IsAiControlled, string? Profile = null);
public record ActiveEncounterEntry(
    string EncounterId,
    string RoundPhase,
    int RoundNumber,
    DateTimeOffset PlanningTimerExpiresAt,
    List<CombatantRef> Combatants,
    bool PlanningTimerEnabled = true);
public record Position(int X, int Y);
/// <summary>The encounter's map in Redis (<c>encounter:map:{id}</c>).</summary>
/// <param name="MapId">The map file it was copied from when the encounter started (3M.2), or null for a blank map.</param>
/// <param name="Terrain">The terrain rows, snapshotted at the start (SPRINT_3M M6); null (encounters from before 3M.2) = blank.</param>
public record MapEntry(
    int GridWidth,
    int GridHeight,
    Dictionary<string, Position> Positions,
    List<string> FogOfWar,
    string? MapId = null,
    List<string>? Terrain = null)
{
    /// <summary>The Rules map: the snapshotted terrain, or a blank map of the grid's size.</summary>
    public RpgGame.Rules.BattleMap ToBattleMap() =>
        Terrain is { Count: > 0 } rows ? RpgGame.Rules.BattleMap.Parse(rows) : RpgGame.Rules.BattleMap.Open(GridWidth, GridHeight);
}

/// <summary>
/// A combatant's status beyond standing (3B.5): "downed" (with bleedout rounds left), "stable"
/// or "dead". Stored in <c>encounter:{id}:status</c>; anyone in the <c>defeated</c> set without
/// an entry here (encounters from before 3B.5) is dead.
/// </summary>
public record CombatantStatusEntry(string Status, int BleedoutRoundsLeft);
