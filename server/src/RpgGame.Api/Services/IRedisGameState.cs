using RpgGame.Api.Models;
using RpgGame.Domain.Entities;

namespace RpgGame.Api.Services;

public interface IRedisGameState
{
    Task<Dictionary<string, PlayerEntry>> GetPlayersAsync(string sessionId);
    Task SetPlayerAsync(string sessionId, string userId, PlayerEntry entry);
    Task<ActiveEncounterEntry?> GetActiveEncounterAsync(string sessionId);
    Task SetActiveEncounterAsync(string sessionId, ActiveEncounterEntry entry);
    Task DeleteActiveEncounterAsync(string sessionId);
    Task<MapEntry?> GetMapAsync(string encounterId);
    Task SetMapAsync(string encounterId, MapEntry map);
    /// <summary>Writes <c>character:live:{key}</c>: current HP and the combat profile id (values live on the combatant row).</summary>
    Task SeedCharacterLiveStateAsync(string characterId, int currentHp, string profileId);
    Task<long> DecrementHpAsync(string characterId, long amount);
    Task SetHpAsync(string characterId, long value);
    Task<bool> IsDefeatedAsync(string encounterId, string combatantId);
    Task MarkDefeatedAsync(string encounterId, string combatantId);
    /// <summary>Back on their feet (3B.3): removes the combatant from the defeated set and its status entry.</summary>
    Task ReviveAsync(string encounterId, string combatantId);
    /// <summary>Downed / stable / dead detail for a defeated combatant (3B.5); null if none was stored.</summary>
    Task<CombatantStatusEntry?> GetStatusAsync(string encounterId, string combatantId);
    Task SetStatusAsync(string encounterId, string combatantId, CombatantStatusEntry status);
    /// <summary>Abilities on cooldown for one combatant (3B.3): ability id → rounds left. Empty when none.</summary>
    Task<Dictionary<string, int>> GetCooldownsAsync(string encounterId, string combatantId);
    /// <summary>Replaces one combatant's cooldowns; an empty map removes the entry.</summary>
    Task SetCooldownsAsync(string encounterId, string combatantId, IReadOnlyDictionary<string, int> cooldowns);
    /// <summary>Conditions on one combatant (3B.4), in the order they were applied. Empty when none.</summary>
    Task<List<ActiveConditionValues>> GetConditionsAsync(string encounterId, string combatantId);
    /// <summary>Replaces one combatant's conditions; an empty list removes the entry.</summary>
    Task SetConditionsAsync(string encounterId, string combatantId, IReadOnlyList<ActiveConditionValues> conditions);

    /// <summary>Every viewer's last known enemy positions (3C.2, SPRINT_3C S6): viewer key → entries. Empty when none.</summary>
    Task<Dictionary<string, List<IntelEntry>>> GetIntelAsync(string encounterId);
    /// <summary>Replaces one viewer key's intel; an empty list removes the entry.</summary>
    Task SetIntelAsync(string encounterId, string viewerKey, IReadOnlyList<IntelEntry> entries);
    /// <summary>Deletes the encounter's intel (when it ends).</summary>
    Task ClearIntelAsync(string encounterId);

    /// <summary>Combatants Hidden from their enemies (3C.3, SPRINT_3C H1, H10): <c>encounter:{id}:hidden</c>. Empty when none.</summary>
    Task<HashSet<string>> GetHiddenAsync(string encounterId);
    /// <summary>Replaces the encounter's Hidden set; an empty one removes the key (also used when the encounter ends).</summary>
    Task SetHiddenAsync(string encounterId, IReadOnlyCollection<string> combatantIds);

    /// <summary>Live stamina by combatant (SPRINT_STAMINA_PROTOTYPE P3): <c>encounter:{id}:stamina</c>. No entry = full.</summary>
    Task<Dictionary<string, StaminaEntry>> GetStaminaAsync(string encounterId);
    Task SetStaminaAsync(string encounterId, string combatantId, StaminaEntry stamina);
    Task ClearStaminaAsync(string encounterId);

    // Planning phase
    Task SetPlannedActionAsync(string encounterId, string combatantId, string actionJson);
    /// <summary>Removes one combatant's plan (an empty plan from the client: "plan nothing yet").</summary>
    Task ClearPlannedActionAsync(string encounterId, string combatantId);
    Task<Dictionary<string, string>> GetAllPlannedActionsAsync(string encounterId);
    Task<bool> HasPlannedActionAsync(string encounterId, string combatantId);
    Task ClearPlannedActionsAsync(string encounterId);

    // Lock-in tracking
    Task AddLockedInAsync(string encounterId, string combatantId);
    Task<bool> IsLockedInAsync(string encounterId, string combatantId);
    Task<long> GetLockedInCountAsync(string encounterId);
    Task AddLockedInBatchAsync(string encounterId, IEnumerable<string> combatantIds);
    Task ClearLockedInAsync(string encounterId);

    // Pending monsters (pre-encounter staging)
    Task<List<PendingMonster>> GetPendingMonstersAsync(string sessionId);
    Task AddPendingMonsterAsync(string sessionId, PendingMonster monster);
    Task ClearPendingMonstersAsync(string sessionId);

    // Resolution support
    Task<int> GetCharacterHpAsync(string characterId);

    /// <summary>
    /// Claims a round for resolution (SPRINT_H2_1 R4): <c>SADD encounter:{id}:claimed_rounds {round}</c>, one atomic command.
    /// True for the first caller only; every later claim of the same round is false. The set expires an hour after the last
    /// claim and is deleted with the encounter's state.
    /// </summary>
    Task<bool> TryClaimRoundAsync(string encounterId, int round);
    /// <summary>Deletes the encounter's claimed rounds (when it ends).</summary>
    Task ClearClaimedRoundsAsync(string encounterId);
    Task StartNextPlanningPhaseAsync(string sessionId, int roundNumber, DateTimeOffset timerExpiresAt);
}
