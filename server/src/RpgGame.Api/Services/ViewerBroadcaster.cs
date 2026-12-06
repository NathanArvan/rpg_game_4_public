using Microsoft.AspNetCore.SignalR;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Hubs;
using RpgGame.Infrastructure.Data;
using RpgGame.Rules;

namespace RpgGame.Api.Services;

/// <summary>A combatant locking in, and which side it's on (enemy lock-ins are the GM's business, SPRINT_3C V8).</summary>
public sealed record LockInNotice(string CharacterName, bool IsParty);

/// <summary>
/// Sends encounter broadcasts to a session (3C, SPRINT_3C V11). With fog of war off, one send to <c>session:{id}</c> with
/// the one payload, exactly as before 3C. With it on, each viewer's group gets that viewer's copy.
/// </summary>
public interface IViewerBroadcaster
{
    Task EncounterStartedAsync(Guid sessionId, EncounterStartedPayload payload);
    Task PlanningPhaseStartedAsync(Guid sessionId, Guid encounterId, PlanningPhaseStartedPayload payload);
    /// <summary>Party lock-ins go to everyone; with fog, enemy lock-ins only to the GM (V8).</summary>
    Task LockedInAsync(Guid sessionId, IEnumerable<LockInNotice> lockIns);
    /// <summary>A monster spawning mid-fight: with fog, to the GM and the viewers who see its cell (V8).</summary>
    Task MonsterAddedAsync(Guid sessionId, Guid encounterId, MonsterAddedPayload payload);
    /// <summary>
    /// A resolved round: <c>ResolutionCompleted</c>, then one <c>CombatantDefeated</c> per newly defeated combatant. With
    /// fog, each viewer gets their own copy and only the defeats it shows (3C PR 2, SPRINT_3C V7, V8).
    /// </summary>
    Task ResolutionCompletedAsync(Guid sessionId, ResolvedRound round);
    /// <summary>Everyone in the session, whatever the fog (AllLockedIn, EncounterEnded, …).</summary>
    Task ToSessionAsync(Guid sessionId, string eventName, object payload);
}

/// <param name="db">Read only when fog is on, to work out who sees what.</param>
public sealed class ViewerBroadcaster(
    IHubContext<GameHub> hubContext,
    IRedisGameState redisState,
    AppDbContext db,
    ILogger<ViewerBroadcaster> logger) : IViewerBroadcaster
{
    public Task ToSessionAsync(Guid sessionId, string eventName, object payload) =>
        hubContext.Clients.Group($"session:{sessionId}").SendAsync(eventName, payload);

    public async Task EncounterStartedAsync(Guid sessionId, EncounterStartedPayload payload)
    {
        var fogged = await FoggedAsync(sessionId, Guid.Parse(payload.EncounterId));
        if (fogged is null)
        {
            await ToSessionAsync(sessionId, HubEvents.Events.EncounterStarted, payload);
            return;
        }
        foreach (var viewer in fogged.Viewers)
            await ToViewerAsync(sessionId, viewer, HubEvents.Events.EncounterStarted,
                PlanningViewFilter.ForViewer(payload, PlanningViewFilter.KnownIds(fogged.State, viewer)));
    }

    public async Task PlanningPhaseStartedAsync(Guid sessionId, Guid encounterId, PlanningPhaseStartedPayload payload)
    {
        var fogged = await FoggedAsync(sessionId, encounterId);
        if (fogged is null)
        {
            await ToSessionAsync(sessionId, HubEvents.Events.PlanningPhaseStarted, payload);
            return;
        }
        // Each player's last known enemy positions (3C.2, SPRINT_3C S4, S7).
        var intel = await redisState.GetIntelAsync(encounterId.ToString()) ?? [];
        foreach (var viewer in fogged.Viewers)
        {
            var known = PlanningViewFilter.KnownIds(fogged.State, viewer);
            var copy = PlanningViewFilter.ForViewer(payload, known);
            if (!viewer.IsGm)
                copy = copy with { Intel = PlanningViewFilter.Intel(intel.GetValueOrDefault(viewer.IntelKey), known, payload.RoundNumber) };
            await ToViewerAsync(sessionId, viewer, HubEvents.Events.PlanningPhaseStarted, copy);
        }
    }

    public async Task ResolutionCompletedAsync(Guid sessionId, ResolvedRound round)
    {
        var viewers = await FoggedViewersAsync(sessionId);
        if (viewers is null)
        {
            await SendResolutionAsync(ToSessionAsync, sessionId, round.Payload);
            return;
        }
        foreach (var viewer in viewers)
            await SendResolutionAsync((sid, name, payload) => ToViewerAsync(sid, viewer, name, payload), sessionId, round.For(viewer));
    }

    private static async Task SendResolutionAsync(
        Func<Guid, string, object, Task> send, Guid sessionId, ResolutionPayload payload)
    {
        await send(sessionId, HubEvents.Events.ResolutionCompleted, payload);
        foreach (var defeatedId in payload.DefeatedCombatantIds)
            await send(sessionId, HubEvents.Events.CombatantDefeated, new CombatantDefeatedPayload(defeatedId));
    }

    public async Task LockedInAsync(Guid sessionId, IEnumerable<LockInNotice> lockIns)
    {
        var notices = lockIns.ToList();
        if (notices.Count == 0) return;
        var active = await redisState.GetActiveEncounterAsync(sessionId.ToString());
        foreach (var notice in notices)
        {
            var payload = new PlayerLockedInPayload(notice.CharacterName);
            if (active is not { FogOfWar: true } || notice.IsParty)
                await ToSessionAsync(sessionId, HubEvents.Events.PlayerLockedIn, payload);
            else if (active.GmUserId is { } gm)
                await hubContext.Clients.Group(ViewerScope.Group(sessionId, gm)).SendAsync(HubEvents.Events.PlayerLockedIn, payload);
        }
    }

    public async Task MonsterAddedAsync(Guid sessionId, Guid encounterId, MonsterAddedPayload payload)
    {
        var fogged = await FoggedAsync(sessionId, encounterId);
        if (fogged is null)
        {
            await ToSessionAsync(sessionId, HubEvents.Events.MonsterAdded, payload);
            return;
        }
        foreach (var viewer in fogged.Viewers)
        {
            var known = PlanningViewFilter.KnownIds(fogged.State, viewer);
            if (known is null || known.Contains(payload.Monster.Id))
                await ToViewerAsync(sessionId, viewer, HubEvents.Events.MonsterAdded, payload);
        }
    }

    private Task ToViewerAsync(Guid sessionId, Viewer viewer, string eventName, object payload) =>
        hubContext.Clients.Group(ViewerScope.Group(sessionId, viewer.UserId)).SendAsync(eventName, payload);

    private sealed record FoggedEncounter(IReadOnlyList<Viewer> Viewers, EncounterState State);

    /// <summary>The viewers when the session's encounter is fogged; null when it isn't (one send).</summary>
    private async Task<IReadOnlyList<Viewer>?> FoggedViewersAsync(Guid sessionId)
    {
        var active = await redisState.GetActiveEncounterAsync(sessionId.ToString());
        if (active is not { FogOfWar: true }) return null;
        var players = await redisState.GetPlayersAsync(sessionId.ToString());
        return ViewerScope.ViewersOf(active, players.Keys);
    }

    /// <summary>The viewers and the live state when the session's encounter is fogged; null when it isn't (one send).</summary>
    private async Task<FoggedEncounter?> FoggedAsync(Guid sessionId, Guid encounterId)
    {
        var active = await redisState.GetActiveEncounterAsync(sessionId.ToString());
        if (active is not { FogOfWar: true }) return null;
        var players = await redisState.GetPlayersAsync(sessionId.ToString());
        var viewers = ViewerScope.ViewersOf(active, players.Keys);
        var state = (await EncounterStateLoader.LoadAsync(db, redisState, encounterId)).ToRulesState();
        logger.LogInformation("ViewerBroadcaster: fogged encounter={EncounterId}, {Count} viewers", encounterId, viewers.Count);
        return new FoggedEncounter(viewers, state);
    }
}
