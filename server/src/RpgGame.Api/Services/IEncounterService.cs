using RpgGame.Api.Contracts.Hub;

namespace RpgGame.Api.Services;

public interface IEncounterService
{
    /// <param name="mapId">A map file's id (3M.2), or null for a blank 20×20 map.</param>
    /// <param name="fogOfWar">Fog of war (3C, SPRINT_3C V5): each player sees only what their character sees.</param>
    /// <param name="intelSharing">How allies share sight with fog on (3C.2, SPRINT_3C S1): "shared" (default) or "callout".</param>
    Task<EncounterStartedResult> StartEncounterAsync(
        string joinCode, string userId, string? mapId = null, bool fogOfWar = false, string? intelSharing = null);
    /// <param name="hidden">Hidden from the party (3C.3, SPRINT_3C H2): it takes effect only in a fogged encounter.</param>
    Task<AddMonsterResult> AddMonsterAsync(
        string joinCode, string gmUserId, string monsterName, bool isAiControlled, string? profileId = null, bool hidden = false);

    /// <summary>
    /// Marks the encounter Ended, logs an "encounter_ended" GameEvent, and clears the session's live
    /// encounter state in Redis so the session returns to the lobby (a new encounter can be started).
    /// </summary>
    Task EndEncounterAsync(Guid encounterId, string winningSide, int finalRoundNumber);
}
