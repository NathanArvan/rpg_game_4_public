using RpgGame.Api.Contracts.Hub;

namespace RpgGame.Api.Services;

public interface IEncounterService
{
    /// <param name="mapId">A map file's id (3M.2), or null for a blank 20×20 map.</param>
    Task<EncounterStartedResult> StartEncounterAsync(string joinCode, string userId, string? mapId = null);
    Task<AddMonsterResult> AddMonsterAsync(string joinCode, string gmUserId, string monsterName, bool isAiControlled, string? profileId = null);

    /// <summary>
    /// Marks the encounter Ended, logs an "encounter_ended" GameEvent, and clears the session's live
    /// encounter state in Redis so the session returns to the lobby (a new encounter can be started).
    /// </summary>
    Task EndEncounterAsync(Guid encounterId, string winningSide, int finalRoundNumber);
}
