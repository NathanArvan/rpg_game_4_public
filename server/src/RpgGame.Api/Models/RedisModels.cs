namespace RpgGame.Api.Models;

public record PlayerEntry(string DisplayName, string CharacterId);
public record CombatantRef(string Id, string UserId, string CombatantType = "player", bool IsAiControlled = false);

/// <summary>A monster staged in the lobby before the encounter starts.</summary>
/// <param name="Profile">Combat profile id; null (entries from before 3B.1) means the default enemy profile.</param>
public record PendingMonster(string Name, bool IsAiControlled, string? Profile = null);
/// <param name="FogOfWar">Fog of war (3C, SPRINT_3C V5): each viewer is sent only what they may know.</param>
/// <param name="GmUserId">The GM, who sees everything (3C, SPRINT_3C V1); null in Quick Battle, whose user is a party viewer.</param>
public record ActiveEncounterEntry(
    string EncounterId,
    string RoundPhase,
    int RoundNumber,
    DateTimeOffset PlanningTimerExpiresAt,
    List<CombatantRef> Combatants,
    bool PlanningTimerEnabled = true,
    bool FogOfWar = false,
    string? GmUserId = null);
public record Position(int X, int Y);
/// <summary>The encounter's map in Redis (<c>encounter:map:{id}</c>).</summary>
/// <param name="MapId">The map file it was copied from when the encounter started (3M.2), or null for a blank map.</param>
/// <param name="Terrain">The terrain rows, snapshotted at the start (SPRINT_3M M6); null (encounters from before 3M.2) = blank.</param>
/// <param name="LeyPoints">The map's ley points as authored (3M.5, SPRINT_3M M15); null (before 3M.5) = none.</param>
/// <param name="Heights">The map's height rows, one digit per cell (3M.4, SPRINT_3M M21); null (flat, or before 3M.4) = all 0.</param>
public record MapEntry(
    int GridWidth,
    int GridHeight,
    Dictionary<string, Position> Positions,
    List<string> FogOfWar,
    string? MapId = null,
    List<string>? Terrain = null,
    List<LeyPointEntry>? LeyPoints = null,
    List<string>? Heights = null)
{
    /// <summary>The Rules map: the snapshotted terrain (or a blank map of the grid's size) with its heights and ley points.</summary>
    public RpgGame.Rules.BattleMap ToBattleMap()
    {
        var map = (Terrain is { Count: > 0 } rows ? RpgGame.Rules.BattleMap.Parse(rows) : RpgGame.Rules.BattleMap.Open(GridWidth, GridHeight))
            .WithHeights(Heights is { Count: > 0 } ? Heights : null);
        return LeyPoints is { Count: > 0 } ley ? map.WithLeyPoints(ley.Select(RpgGame.Api.Maps.LeyPointFile.ToSpec).ToList()) : map;
    }
}

/// <summary>A ley point in the Redis map entry, as authored in its map file (3M.5).</summary>
/// <param name="Shape">"point", "area", "line" or "all".</param>
public record LeyPointEntry(string Id, string Shape, int Power, string? Aspect, Position? At, int? Radius, List<Position>? Path);

/// <summary>
/// A combatant's status beyond standing (3B.5): "downed" (with bleedout rounds left), "stable"
/// or "dead". Stored in <c>encounter:{id}:status</c>; anyone in the <c>defeated</c> set without
/// an entry here (encounters from before 3B.5) is dead.
/// </summary>
public record CombatantStatusEntry(string Status, int BleedoutRoundsLeft);
