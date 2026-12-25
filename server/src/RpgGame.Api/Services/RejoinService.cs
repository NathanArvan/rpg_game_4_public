using Microsoft.EntityFrameworkCore;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Maps;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;
using System.Text.Json;

namespace RpgGame.Api.Services;

public interface IRejoinService
{
    /// <summary>
    /// The session and its active encounter as <paramref name="userId"/> may see them (H2.1, SPRINT_H2_1 R5): for a client
    /// coming back after a page reload or a dropped connection. Any member of the session's campaign.
    /// </summary>
    /// <exception cref="GameActionException">An unknown join code, or the caller isn't in the campaign.</exception>
    Task<RejoinSessionResult> RejoinAsync(string joinCode, string userId);
}

/// <summary>
/// Builds the rejoin snapshot (SPRINT_H2_1 R5, R6) from Postgres + Redis, through the same mapping (<see cref="CombatantDtos"/>,
/// <see cref="EncounterLaunch.MapDtoFor"/>) and the same viewer filters (<see cref="ViewerScope"/>,
/// <see cref="PlanningViewFilter"/>) as the broadcasts, so a rejoining player knows exactly what they knew before.
/// </summary>
public sealed class RejoinService(
    AppDbContext db,
    IRedisGameState redisState,
    ILogger<RejoinService> logger,
    MapCatalog? maps = null) : IRejoinService
{
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public async Task<RejoinSessionResult> RejoinAsync(string joinCode, string userId)
    {
        var gameSession = await db.GameSessions.AsNoTracking().FirstOrDefaultAsync(s => s.JoinCode == joinCode)
            ?? throw new GameActionException("Invalid join code.");
        var member = await db.CampaignMembers.AsNoTracking()
            .FirstOrDefaultAsync(m => m.CampaignId == gameSession.CampaignId && m.UserId == userId)
            ?? throw new GameActionException("You aren't in this session.");

        var sessionId = gameSession.Id.ToString();
        var players = (await redisState.GetPlayersAsync(sessionId))
            .Select(kv => new PlayerPresenceChangedPayload(
                kv.Key, kv.Value.DisplayName, string.IsNullOrEmpty(kv.Value.CharacterId) ? null : kv.Value.CharacterId, true))
            .ToList();

        var active = await redisState.GetActiveEncounterAsync(sessionId);
        var snapshot = active is null ? null : await SnapshotAsync(active, userId);
        // Quick Battle's user is the campaign's GM, but their screen is the player view.
        bool isGm = member.Role == CampaignRole.Gm && active?.QuickBattlePresetId is null;

        logger.LogInformation("Rejoin: user={UserId} session={SessionId} encounter={EncounterId} phase={Phase}",
            userId, sessionId, active?.EncounterId, active?.RoundPhase);
        return new RejoinSessionResult(joinCode, gameSession.CampaignId, gameSession.Id, isGm, players,
            active?.QuickBattlePresetId, snapshot);
    }

    private async Task<EncounterSnapshot?> SnapshotAsync(Models.ActiveEncounterEntry active, string userId)
    {
        var encounterId = Guid.Parse(active.EncounterId);
        LoadedEncounter loaded;
        try { loaded = await EncounterStateLoader.LoadAsync(db, redisState, encounterId); }
        catch (InvalidOperationException ex)
        {
            // Redis says there's a battle, but its map or row is gone (a half-cleared encounter): treat it as over.
            logger.LogWarning("Rejoin: encounter={EncounterId} can't be loaded: {Reason}", encounterId, ex.Message);
            return null;
        }
        if (loaded.Encounter.Status != EncounterStatus.Active) return null;

        var map = loaded.Map;
        var battleMap = map.ToBattleMap();
        var records = loaded.Records.Values.ToList();

        // Who this viewer is and what they may know (SPRINT_3C V1, V8): everything without fog.
        var viewer = ViewerScope.ViewerFor(active, userId);
        var known = active.FogOfWar ? PlanningViewFilter.KnownIds(loaded.ToRulesState(), viewer) : null;

        var started = PlanningViewFilter.ForViewer(new EncounterStartedPayload(
            active.EncounterId,
            records.Select(r => CombatantDtos.Combatant(r.Entity, r.State.Hp, r.State.Hidden)).ToList(),
            EncounterLaunch.MapDtoFor(map, maps?.Find(map.MapId)?.Name),
            active.FogOfWar,
            active.IntelSharing), known);

        var timerLeft = active.PlanningTimerEnabled && active.RoundPhase == "planning"
            ? Math.Max(0, (int)Math.Ceiling((active.PlanningTimerExpiresAt - DateTimeOffset.UtcNow).TotalSeconds))
            : 0;
        var planning = PlanningViewFilter.ForViewer(new PlanningPhaseStartedPayload(
            active.RoundNumber,
            timerLeft,
            records.Select(r => CombatantDtos.Planning(r.Entity, r.State.Hp, r.State.Status, r.State.BleedoutRoundsLeft,
                r.State.Cooldowns, r.StoredConditions, r.State.Position, battleMap, r.State.Hidden,
                active.Rules, r.State.Stamina)).ToList(),
            RulesWireMapping.ApCosts(active.CallOutAllowed, active.Rules),
            StaminaRules: StaminaMode.RulesDto(active.Rules)), known);
        if (active.FogOfWar && !viewer.IsGm)
        {
            var intel = await redisState.GetIntelAsync(active.EncounterId) ?? [];
            planning = planning with
            {
                Intel = PlanningViewFilter.Intel(intel.GetValueOrDefault(viewer.IntelKey), known, active.RoundNumber),
            };
        }

        // The caller's own queues: their characters, and (the GM) their manual monsters; never the AI's.
        var plansJson = await redisState.GetAllPlannedActionsAsync(active.EncounterId);
        var myPlans = new Dictionary<string, PlannedActionArray>();
        foreach (var r in records.Where(r => r.Entity.UserId == userId
                                             && (r.Entity.CombatantType == "player" || !r.Entity.IsAiControlled)))
        {
            var id = r.Entity.Id.ToString();
            if (plansJson.TryGetValue(id, out var json)
                && JsonSerializer.Deserialize<PlannedActionArray>(json, _jsonOptions) is { } plan)
                myPlans[id] = plan;
        }

        // Lock-ins as the broadcasts tell them (SPRINT_3C V8): with fog, a player hears only their own side's.
        var lockedIn = new List<string>();
        foreach (var r in records)
        {
            bool party = ViewerScope.IsParty(r.Entity.CombatantType);
            if (active.FogOfWar && !viewer.IsGm && !party) continue;
            if (await redisState.IsLockedInAsync(active.EncounterId, r.Entity.Id.ToString()))
                lockedIn.Add(r.Entity.CharacterName);
        }

        return new EncounterSnapshot(
            started,
            planning,
            active.RoundPhase,
            active.PlanningTimerEnabled && active.RoundPhase == "planning" ? active.PlanningTimerExpiresAt.ToString("O") : null,
            myPlans,
            lockedIn);
    }
}
