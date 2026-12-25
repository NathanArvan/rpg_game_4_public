using RpgGame.Domain.Entities;
using RpgGame.Api.Models;
using StackExchange.Redis;
using System.Text.Json;

namespace RpgGame.Api.Services;

public class RedisGameState : IRedisGameState
{
    private readonly IConnectionMultiplexer _redis;

    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public RedisGameState(IConnectionMultiplexer redis)
    {
        _redis = redis;
    }

    public async Task<Dictionary<string, PlayerEntry>> GetPlayersAsync(string sessionId)
    {
        var db = _redis.GetDatabase();
        var entries = await db.HashGetAllAsync($"session:{sessionId}:players");
        var result = new Dictionary<string, PlayerEntry>();
        foreach (var entry in entries)
        {
            var player = JsonSerializer.Deserialize<PlayerEntry>(entry.Value.ToString()!, _jsonOptions);
            if (player is not null)
                result[entry.Name.ToString()] = player;
        }
        return result;
    }

    public async Task SetPlayerAsync(string sessionId, string userId, PlayerEntry entry)
    {
        var db = _redis.GetDatabase();
        await db.HashSetAsync($"session:{sessionId}:players", userId, JsonSerializer.Serialize(entry, _jsonOptions));
    }

    public async Task<ActiveEncounterEntry?> GetActiveEncounterAsync(string sessionId)
    {
        var db = _redis.GetDatabase();
        var json = await db.StringGetAsync($"session:{sessionId}:active_encounter");
        if (!json.HasValue) return null;
        return JsonSerializer.Deserialize<ActiveEncounterEntry>(json.ToString(), _jsonOptions);
    }

    public async Task SetActiveEncounterAsync(string sessionId, ActiveEncounterEntry entry)
    {
        var db = _redis.GetDatabase();
        await db.StringSetAsync($"session:{sessionId}:active_encounter", JsonSerializer.Serialize(entry, _jsonOptions));
    }

    public async Task DeleteActiveEncounterAsync(string sessionId)
    {
        var db = _redis.GetDatabase();
        await db.KeyDeleteAsync($"session:{sessionId}:active_encounter");
    }

    public async Task<MapEntry?> GetMapAsync(string encounterId)
    {
        var db = _redis.GetDatabase();
        var json = await db.StringGetAsync($"encounter:map:{encounterId}");
        if (!json.HasValue) return null;
        return JsonSerializer.Deserialize<MapEntry>(json.ToString(), _jsonOptions);
    }

    public async Task SetMapAsync(string encounterId, MapEntry map)
    {
        var db = _redis.GetDatabase();
        await db.StringSetAsync($"encounter:map:{encounterId}", JsonSerializer.Serialize(map, _jsonOptions));
    }

    public async Task SeedCharacterLiveStateAsync(string characterId, int currentHp, string profileId)
    {
        var db = _redis.GetDatabase();
        await db.HashSetAsync($"character:live:{characterId}", new HashEntry[]
        {
            new("currentHp", currentHp),
            new("profile", profileId),
        });
    }

    public async Task<long> DecrementHpAsync(string characterId, long amount)
    {
        var db = _redis.GetDatabase();
        return await db.HashDecrementAsync($"character:live:{characterId}", "currentHp", amount);
    }

    public async Task SetHpAsync(string characterId, long value)
    {
        var db = _redis.GetDatabase();
        await db.HashSetAsync($"character:live:{characterId}", "currentHp", value);
    }

    public async Task<bool> IsDefeatedAsync(string encounterId, string combatantId)
    {
        var db = _redis.GetDatabase();
        return await db.SetContainsAsync($"encounter:{encounterId}:defeated", combatantId);
    }

    public async Task MarkDefeatedAsync(string encounterId, string combatantId)
    {
        var db = _redis.GetDatabase();
        await db.SetAddAsync($"encounter:{encounterId}:defeated", combatantId);
    }

    public async Task ReviveAsync(string encounterId, string combatantId)
    {
        var db = _redis.GetDatabase();
        await db.SetRemoveAsync($"encounter:{encounterId}:defeated", combatantId);
        await db.HashDeleteAsync($"encounter:{encounterId}:status", combatantId);
    }

    // Stored as "downed:2", "stable:0" or "dead:0" (status:bleedout rounds left).
    public async Task<CombatantStatusEntry?> GetStatusAsync(string encounterId, string combatantId)
    {
        var db = _redis.GetDatabase();
        var value = await db.HashGetAsync($"encounter:{encounterId}:status", combatantId);
        if (value.IsNullOrEmpty) return null;
        var parts = value.ToString().Split(':');
        return new CombatantStatusEntry(parts[0], parts.Length > 1 && int.TryParse(parts[1], out var n) ? n : 0);
    }

    public async Task SetStatusAsync(string encounterId, string combatantId, CombatantStatusEntry status)
    {
        var db = _redis.GetDatabase();
        await db.HashSetAsync($"encounter:{encounterId}:status", combatantId, $"{status.Status}:{status.BleedoutRoundsLeft}");
    }

    // Ability cooldowns (3B.3): encounter:{id}:cooldowns, combatantId → JSON { abilityId: roundsLeft }.
    // Per encounter rather than in character:live (keyed by character ID, which outlives the
    // encounter), so cooldowns never leak into the next fight.
    public async Task<Dictionary<string, int>> GetCooldownsAsync(string encounterId, string combatantId)
    {
        var db = _redis.GetDatabase();
        var value = await db.HashGetAsync($"encounter:{encounterId}:cooldowns", combatantId);
        return value.IsNullOrEmpty
            ? []
            : JsonSerializer.Deserialize<Dictionary<string, int>>(value.ToString(), _jsonOptions) ?? [];
    }

    public async Task SetCooldownsAsync(string encounterId, string combatantId, IReadOnlyDictionary<string, int> cooldowns)
    {
        var db = _redis.GetDatabase();
        var key = $"encounter:{encounterId}:cooldowns";
        if (cooldowns.Count == 0)
            await db.HashDeleteAsync(key, combatantId);
        else
            await db.HashSetAsync(key, combatantId, JsonSerializer.Serialize(cooldowns, _jsonOptions));
    }

    // Conditions (3B.4): encounter:{id}:conditions, combatantId → JSON list of
    // { condition: <definition>, roundsLeft, sourceId }. Per encounter, like cooldowns, so conditions
    // never carry into the next fight; each entry holds its own copy of the definition.
    public async Task<List<ActiveConditionValues>> GetConditionsAsync(string encounterId, string combatantId)
    {
        var db = _redis.GetDatabase();
        var value = await db.HashGetAsync($"encounter:{encounterId}:conditions", combatantId);
        return value.IsNullOrEmpty
            ? []
            : JsonSerializer.Deserialize<List<ActiveConditionValues>>(value.ToString(), _jsonOptions) ?? [];
    }

    public async Task SetConditionsAsync(string encounterId, string combatantId, IReadOnlyList<ActiveConditionValues> conditions)
    {
        var db = _redis.GetDatabase();
        var key = $"encounter:{encounterId}:conditions";
        if (conditions.Count == 0)
            await db.HashDeleteAsync(key, combatantId);
        else
            await db.HashSetAsync(key, combatantId, JsonSerializer.Serialize(conditions, _jsonOptions));
    }

    // Intel (3C.2, SPRINT_3C S6): encounter:{id}:intel, viewer key ("party" or "user:{id}") → JSON list of last known
    // enemy positions. Per encounter, like cooldowns and conditions; deleted when the encounter ends.
    public async Task<Dictionary<string, List<IntelEntry>>> GetIntelAsync(string encounterId)
    {
        var db = _redis.GetDatabase();
        var entries = await db.HashGetAllAsync($"encounter:{encounterId}:intel");
        return entries.ToDictionary(
            e => e.Name.ToString(),
            e => JsonSerializer.Deserialize<List<IntelEntry>>(e.Value.ToString(), _jsonOptions) ?? []);
    }

    public async Task SetIntelAsync(string encounterId, string viewerKey, IReadOnlyList<IntelEntry> entries)
    {
        var db = _redis.GetDatabase();
        var key = $"encounter:{encounterId}:intel";
        if (entries.Count == 0)
            await db.HashDeleteAsync(key, viewerKey);
        else
            await db.HashSetAsync(key, viewerKey, JsonSerializer.Serialize(entries, _jsonOptions));
    }

    public async Task ClearIntelAsync(string encounterId)
    {
        var db = _redis.GetDatabase();
        await db.KeyDeleteAsync($"encounter:{encounterId}:intel");
    }

    // Hidden (3C.3, SPRINT_3C H10): encounter:{id}:hidden, a set of combatant ids. Replaced after each round from the
    // resolver's state; deleted when empty and when the encounter ends.
    public async Task<HashSet<string>> GetHiddenAsync(string encounterId)
    {
        var db = _redis.GetDatabase();
        var members = await db.SetMembersAsync($"encounter:{encounterId}:hidden");
        return members.Select(m => m.ToString()).ToHashSet();
    }

    public async Task SetHiddenAsync(string encounterId, IReadOnlyCollection<string> combatantIds)
    {
        var db = _redis.GetDatabase();
        var key = $"encounter:{encounterId}:hidden";
        await db.KeyDeleteAsync(key);
        if (combatantIds.Count > 0)
            await db.SetAddAsync(key, combatantIds.Select(id => (RedisValue)id).ToArray());
    }

    // Stamina (stamina prototype, SPRINT_STAMINA_PROTOTYPE P3): encounter:{id}:stamina, combatantId → JSON { stamina,
    // steadyRounds }. Written after each round for those it changed; deleted when the encounter ends.
    public async Task<Dictionary<string, StaminaEntry>> GetStaminaAsync(string encounterId)
    {
        var db = _redis.GetDatabase();
        var entries = await db.HashGetAllAsync($"encounter:{encounterId}:stamina");
        return entries.ToDictionary(e => e.Name.ToString(),
            e => JsonSerializer.Deserialize<StaminaEntry>(e.Value.ToString(), _jsonOptions)!);
    }

    public async Task SetStaminaAsync(string encounterId, string combatantId, StaminaEntry stamina) =>
        await _redis.GetDatabase().HashSetAsync($"encounter:{encounterId}:stamina", combatantId,
            JsonSerializer.Serialize(stamina, _jsonOptions));

    public async Task ClearStaminaAsync(string encounterId) =>
        await _redis.GetDatabase().KeyDeleteAsync($"encounter:{encounterId}:stamina");

    // --- Planning phase ---

    public async Task SetPlannedActionAsync(string encounterId, string combatantId, string actionJson)
    {
        var db = _redis.GetDatabase();
        await db.HashSetAsync($"encounter:{encounterId}:planned_actions", combatantId, actionJson);
    }

    public async Task ClearPlannedActionAsync(string encounterId, string combatantId)
    {
        var db = _redis.GetDatabase();
        await db.HashDeleteAsync($"encounter:{encounterId}:planned_actions", combatantId);
    }

    public async Task<Dictionary<string, string>> GetAllPlannedActionsAsync(string encounterId)
    {
        var db = _redis.GetDatabase();
        var entries = await db.HashGetAllAsync($"encounter:{encounterId}:planned_actions");
        return entries.ToDictionary(e => e.Name.ToString(), e => e.Value.ToString());
    }

    public async Task<bool> HasPlannedActionAsync(string encounterId, string combatantId)
    {
        var db = _redis.GetDatabase();
        return await db.HashExistsAsync($"encounter:{encounterId}:planned_actions", combatantId);
    }

    public async Task ClearPlannedActionsAsync(string encounterId)
    {
        var db = _redis.GetDatabase();
        await db.KeyDeleteAsync($"encounter:{encounterId}:planned_actions");
    }

    // --- Lock-in tracking ---

    public async Task AddLockedInAsync(string encounterId, string combatantId)
    {
        var db = _redis.GetDatabase();
        await db.SetAddAsync($"encounter:{encounterId}:locked_in", combatantId);
    }

    public async Task<bool> IsLockedInAsync(string encounterId, string combatantId)
    {
        var db = _redis.GetDatabase();
        return await db.SetContainsAsync($"encounter:{encounterId}:locked_in", combatantId);
    }

    public async Task<long> GetLockedInCountAsync(string encounterId)
    {
        var db = _redis.GetDatabase();
        return await db.SetLengthAsync($"encounter:{encounterId}:locked_in");
    }

    public async Task AddLockedInBatchAsync(string encounterId, IEnumerable<string> combatantIds)
    {
        var db = _redis.GetDatabase();
        var values = combatantIds.Select(id => (RedisValue)id).ToArray();
        if (values.Length > 0)
            await db.SetAddAsync($"encounter:{encounterId}:locked_in", values);
    }

    public async Task ClearLockedInAsync(string encounterId)
    {
        var db = _redis.GetDatabase();
        await db.KeyDeleteAsync($"encounter:{encounterId}:locked_in");
    }

    // --- Pending monsters (pre-encounter staging) ---

    public async Task<List<PendingMonster>> GetPendingMonstersAsync(string sessionId)
    {
        var db = _redis.GetDatabase();
        var values = await db.ListRangeAsync($"session:{sessionId}:pending_monsters");
        return values.Select(v => ParsePendingMonster(v.ToString())).ToList();
    }

    public async Task AddPendingMonsterAsync(string sessionId, PendingMonster monster)
    {
        var db = _redis.GetDatabase();
        await db.ListRightPushAsync($"session:{sessionId}:pending_monsters", JsonSerializer.Serialize(monster, _jsonOptions));
    }

    /// <summary>Entries are JSON; a plain name (written before monsters could be AI-controlled) is a manual monster.</summary>
    internal static PendingMonster ParsePendingMonster(string value)
    {
        if (value.StartsWith('{'))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<PendingMonster>(value, _jsonOptions);
                if (parsed is not null) return parsed;
            }
            catch (JsonException) { /* fall through: treat as a name */ }
        }
        return new PendingMonster(value, false);
    }

    public async Task ClearPendingMonstersAsync(string sessionId)
    {
        var db = _redis.GetDatabase();
        await db.KeyDeleteAsync($"session:{sessionId}:pending_monsters");
    }

    // --- Resolution support ---

    public async Task<int> GetCharacterHpAsync(string characterId)
    {
        var db = _redis.GetDatabase();
        var value = await db.HashGetAsync($"character:live:{characterId}", "currentHp");
        return value.HasValue ? (int)(long)value : 0;
    }

    public async Task<bool> TryClaimRoundAsync(string encounterId, int round)
    {
        var db = _redis.GetDatabase();
        var key = $"encounter:{encounterId}:claimed_rounds";
        var claimed = await db.SetAddAsync(key, round);
        if (claimed) await db.KeyExpireAsync(key, ClaimedRoundsTtl);
        return claimed;
    }

    public async Task ClearClaimedRoundsAsync(string encounterId)
    {
        var db = _redis.GetDatabase();
        await db.KeyDeleteAsync($"encounter:{encounterId}:claimed_rounds");
    }

    /// <summary>How long the claimed rounds outlive the last claim (SPRINT_H2_1 R4): a crashed encounter's set goes on its own.</summary>
    public static readonly TimeSpan ClaimedRoundsTtl = TimeSpan.FromHours(1);

    public async Task StartNextPlanningPhaseAsync(string sessionId, int roundNumber, DateTimeOffset timerExpiresAt)
    {
        var db = _redis.GetDatabase();
        var json = await db.StringGetAsync($"session:{sessionId}:active_encounter");
        if (!json.HasValue) return;
        var entry = JsonSerializer.Deserialize<ActiveEncounterEntry>(json.ToString(), _jsonOptions);
        if (entry is null) return;
        var updated = entry with
        {
            RoundPhase = "planning",
            RoundNumber = roundNumber,
            PlanningTimerExpiresAt = timerExpiresAt,
        };
        await db.StringSetAsync($"session:{sessionId}:active_encounter", JsonSerializer.Serialize(updated, _jsonOptions));
    }
}
