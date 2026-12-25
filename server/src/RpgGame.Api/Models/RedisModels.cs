namespace RpgGame.Api.Models;

public record PlayerEntry(string DisplayName, string CharacterId);
public record CombatantRef(string Id, string UserId, string CombatantType = "player", bool IsAiControlled = false);

/// <summary>A monster staged in the lobby before the encounter starts.</summary>
/// <param name="Profile">Combat profile id; null (entries from before 3B.1) means the default enemy profile.</param>
/// <param name="Hidden">Starts the encounter Hidden from the party (3C.3, SPRINT_3C H2).</param>
public record PendingMonster(string Name, bool IsAiControlled, string? Profile = null, bool Hidden = false);
/// <param name="FogOfWar">Fog of war (3C, SPRINT_3C V5): each viewer is sent only what they may know.</param>
/// <param name="GmUserId">The GM, who sees everything (3C, SPRINT_3C V1); null in Quick Battle, whose user is a party viewer.</param>
/// <param name="IntelSharing">How allies share sight in a fogged encounter (3C.2, SPRINT_3C S1): "shared" or "callout".</param>
/// <param name="QuickBattlePresetId">The battle preset a Quick Battle was started from (H2.1 SPRINT_H2_1 R5: a rejoining client
/// shows its Quick Battle panel again); null for a GM's encounter.</param>
public record ActiveEncounterEntry(
    string EncounterId,
    string RoundPhase,
    int RoundNumber,
    DateTimeOffset PlanningTimerExpiresAt,
    List<CombatantRef> Combatants,
    bool PlanningTimerEnabled = true,
    bool FogOfWar = false,
    string? GmUserId = null,
    string IntelSharing = "shared",
    string? QuickBattlePresetId = null,
    bool StaminaRules = false)
{
    /// <summary>The rules this encounter is played by (stamina prototype, SPRINT_STAMINA_PROTOTYPE P3).</summary>
    public RpgGame.Rules.RulesConfig Rules => Services.StaminaMode.Config(StaminaRules);

    /// <summary>Allies may Call Out (3C.2, SPRINT_3C S2): a fogged encounter whose players see only their own characters' sight.</summary>
    public bool CallOutAllowed => FogOfWar && IntelSharing == RpgGame.Domain.Entities.IntelSharingModes.CallOut;
}
public record Position(int X, int Y);

/// <summary>A combatant's live stamina in <c>encounter:{id}:stamina</c> (SPRINT_STAMINA_PROTOTYPE P3); no entry = full.</summary>
/// <param name="SteadyRounds">Rounds, the next one included, during which it can't be Staggered.</param>
public record StaminaEntry(int Stamina, int SteadyRounds = 0);

/// <summary>
/// A last known enemy position (3C.2, SPRINT_3C S4): an enemy a viewer no longer sees, where it was last seen or reported.
/// Stored per viewer key in <c>encounter:{id}:intel</c>.
/// </summary>
/// <param name="Round">The round it was gathered in.</param>
/// <param name="Tick">0-based tick of that round.</param>
/// <param name="Source">"seen" (one of the viewer's own sources saw it) or "reported" (an ally's Call Out).</param>
/// <param name="ReporterName">Who called it out, for "reported".</param>
public record IntelEntry(
    string CombatantId,
    string Name,
    Position Cell,
    int Round,
    int Tick,
    string Source,
    string? ReporterName = null);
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
/// A combatant's status beyond standing (3B.5): "downed" (with bleedout rounds left), "stable",
/// "dead" or "escaped" (SPRINT_H2_2 E5). Stored in <c>encounter:{id}:status</c>; anyone in the <c>defeated</c> set without
/// an entry here (encounters from before 3B.5) is dead.
/// </summary>
public record CombatantStatusEntry(string Status, int BleedoutRoundsLeft);
