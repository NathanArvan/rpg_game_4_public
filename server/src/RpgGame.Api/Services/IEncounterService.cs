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
    /// Ends the encounter exactly once (SPRINT_H2_1 R1, R2): marks it Ended, writes each character's result (HP, an injury
    /// for falling) back from the round's final state with a <c>character_result</c> event each, logs an
    /// <c>encounter_ended</c> GameEvent, all in one transaction, then clears the session's live encounter state in Redis so
    /// the session returns to the lobby. Returns the characters' results, or null (having written nothing) when the encounter
    /// had already ended.
    /// </summary>
    Task<IReadOnlyList<CharacterResultDto>?> EndEncounterAsync(Guid encounterId, string winningSide, int finalRoundNumber);

    /// <summary>
    /// The GM's ⏹ End encounter (SPRINT_H2_1 P5): the session's active encounter is marked Ended as "abandoned" and its
    /// Redis state cleared, and nothing is written back to its characters. GM only.
    /// </summary>
    Task<AbandonEncounterResult> AbandonEncounterAsync(string joinCode, string userId);
}

/// <param name="FinalRoundNumber">The round the encounter was in when it was abandoned.</param>
public record AbandonEncounterResult(Guid SessionId, Guid EncounterId, int FinalRoundNumber);

/// <summary>How an encounter ended (EncounterEndedPayload.WinningSide).</summary>
public static class EncounterOutcomes
{
    public const string Party = "party";
    public const string Enemy = "enemy";
    public const string Draw = "draw";
    /// <summary>The party got away (SPRINT_H2_2 E6): nobody left standing on the map, at least one escaped.</summary>
    public const string Retreat = "retreat";
    /// <summary>Ended by the GM (SPRINT_H2_1 P5): it doesn't count.</summary>
    public const string Abandoned = "abandoned";
}
