using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Services;

namespace RpgGame.Api.Hubs;

[Authorize]
public class GameHub(
    ISessionService sessionSvc,
    IRejoinService rejoinSvc,
    IEncounterService encounterSvc,
    IPlanningService planningSvc,
    IRoundOrchestrator roundOrchestrator,
    IAiPlanningService aiPlanningSvc,
    IQuickBattleService quickBattleSvc,
    IViewerBroadcaster broadcaster,
    IPlanningTimer planningTimer,
    ILogger<GameHub> logger) : Hub
{
    public override Task OnConnectedAsync()
    {
        logger.LogInformation("Client connected: {ConnectionId}, User: {UserId}", Context.ConnectionId, Context.UserIdentifier);
        return base.OnConnectedAsync();
    }

    public async Task JoinSession(string joinCode, string displayName, string? characterId)
    {
        logger.LogInformation("JoinSession called: joinCode={JoinCode}, displayName={DisplayName}, userId={UserId}", joinCode, displayName, Context.UserIdentifier);

        JoinSessionResult r;
        try
        {
            r = await sessionSvc.JoinSessionAsync(joinCode, Context.UserIdentifier!, displayName, characterId);
        }
        catch (GameActionException ex)
        {
            // The caller sees why ("Mira is still in a battle in another session.", SPRINT_H2_1 P5).
            throw new HubException(ex.Message);
        }

        var groupName = $"session:{r.SessionId}";
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
        // The caller's own group (3C, SPRINT_3C V11): fogged broadcasts are sent per viewer.
        await Groups.AddToGroupAsync(Context.ConnectionId, ViewerScope.Group(r.SessionId, Context.UserIdentifier!));

        foreach (var p in r.ExistingPlayerPayloads)
            await Clients.Caller.SendAsync(HubEvents.Events.PlayerPresenceChanged, p);

        logger.LogInformation("Broadcasting PlayerPresenceChanged to group {GroupName}", groupName);
        await Clients.Group(groupName).SendAsync(HubEvents.Events.PlayerPresenceChanged, r.NewPlayerPayload);
    }

    /// <summary>
    /// Back into a session after a page reload or a dropped connection (H2.1, SPRINT_H2_1 R5), for any member of it: the
    /// connection joins the session's groups again (an automatic reconnect gets a new connection, which isn't in them), and
    /// the caller gets the session and its battle as they may see it. Nothing is broadcast.
    /// </summary>
    public async Task<RejoinSessionResult> RejoinSession(string joinCode)
    {
        RejoinSessionResult r;
        try
        {
            r = await rejoinSvc.RejoinAsync(joinCode, Context.UserIdentifier!);
        }
        catch (GameActionException ex)
        {
            throw new HubException(ex.Message);
        }
        await Groups.AddToGroupAsync(Context.ConnectionId, $"session:{r.GameSessionId}");
        await Groups.AddToGroupAsync(Context.ConnectionId, ViewerScope.Group(r.GameSessionId, Context.UserIdentifier!));
        return r;
    }

    /// <param name="mapId">The map to fight on (3M.2): a map file's id, or null for a blank 20×20 map.</param>
    /// <param name="fogOfWar">Fog of war (3C, SPRINT_3C V5): each player sees only what their character sees.</param>
    /// <param name="intelSharing">With fog (3C.2, SPRINT_3C S1): "shared" (allies see what any of them sees, the default) or
    /// "callout" (each player sees through their own characters, plus what allies Call Out).</param>
    public async Task StartEncounter(string joinCode, string? mapId, bool fogOfWar = false, string? intelSharing = null)
    {
        EncounterStartedResult r;
        try
        {
            r = await encounterSvc.StartEncounterAsync(joinCode, Context.UserIdentifier!, mapId, fogOfWar, intelSharing);
        }
        catch (GameActionException ex)
        {
            throw new HubException(ex.Message);
        }

        await broadcaster.EncounterStartedAsync(r.SessionId, r.Payload);
        await roundOrchestrator.StartPlanningPhaseAsync(Guid.Parse(r.Payload.EncounterId), r.SessionId, r.PlanningPayload);
    }

    /// <summary>
    /// ⏹ End encounter (H2.1, SPRINT_H2_1 P5), GM only: the battle is abandoned. It's marked Ended, its live state is
    /// cleared, nothing is written back to the characters, and everyone gets EncounterEnded with "abandoned".
    /// </summary>
    public async Task AbandonEncounter(string joinCode)
    {
        try
        {
            var r = await encounterSvc.AbandonEncounterAsync(joinCode, Context.UserIdentifier!);
            planningTimer.Cancel(r.EncounterId);
            await broadcaster.ToSessionAsync(r.SessionId, HubEvents.Events.EncounterEnded,
                new EncounterEndedPayload(r.EncounterId, EncounterOutcomes.Abandoned, r.FinalRoundNumber, []));
        }
        catch (GameActionException ex) when (ex.IsActionRejected)
        {
            await Clients.Caller.SendAsync(HubEvents.Events.ActionRejected, new ActionRejectedPayload(ex.Message));
        }
    }

    public IReadOnlyList<QuickBattlePresetDto> GetQuickBattlePresets() => quickBattleSvc.ListPresets();

    /// <summary>
    /// One-click battle: new campaign + session + encounter from a preset, with the caller controlling
    /// the whole party against AI enemies. Returns the new session so the client can act in it.
    /// </summary>
    public async Task<QuickBattleStartedResult> StartQuickBattle(string presetId, bool staminaRules)
    {
        QuickBattleStart r;
        try
        {
            r = await quickBattleSvc.StartAsync(Context.UserIdentifier!, presetId, staminaRules);
        }
        catch (GameActionException ex)
        {
            throw new HubException(ex.Message);
        }
        var groupName = $"session:{r.Session.GameSessionId}";
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
        await Groups.AddToGroupAsync(Context.ConnectionId, ViewerScope.Group(r.Session.GameSessionId, Context.UserIdentifier!));

        await broadcaster.EncounterStartedAsync(r.Session.GameSessionId, r.Encounter.Payload);
        await roundOrchestrator.StartPlanningPhaseAsync(
            Guid.Parse(r.Encounter.Payload.EncounterId), r.Session.GameSessionId, r.Encounter.PlanningPayload);
        return r.Session;
    }

    /// <param name="combatantId">Which of the caller's characters this is for; null if they control only one.</param>
    public async Task PlanAction(string joinCode, PlannedActionArray plannedAction, string? combatantId)
    {
        try
        {
            await planningSvc.PlanActionAsync(joinCode, Context.UserIdentifier!, plannedAction, combatantId);
            // No broadcast — plans are private until lock-in.
        }
        catch (GameActionException ex) when (ex.IsActionRejected)
        {
            await Clients.Caller.SendAsync(HubEvents.Events.ActionRejected, new ActionRejectedPayload(ex.Message));
        }
    }

    public async Task LockIn(string joinCode)
    {
        try
        {
            var result = await planningSvc.LockInAsync(joinCode, Context.UserIdentifier!);

            var names = result.LockedInNames ?? [result.CharacterName];
            logger.LogInformation("LockIn: {Names} locked in (allLockedIn={AllLockedIn})", string.Join(", ", names), result.AllLockedIn);
            await broadcaster.LockedInAsync(result.SessionId, names.Select(name => new LockInNotice(name, IsParty: true)));

            if (result.AllLockedIn)
                await roundOrchestrator.ResolveAndAdvanceAsync(Guid.Parse(result.EncounterId), result.SessionId);
        }
        catch (GameActionException ex) when (ex.IsActionRejected)
        {
            await Clients.Caller.SendAsync(HubEvents.Events.ActionRejected, new ActionRejectedPayload(ex.Message));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled error in LockIn for joinCode={JoinCode}, user={UserId}", joinCode, Context.UserIdentifier);
            await Clients.Caller.SendAsync(HubEvents.Events.ActionRejected, new ActionRejectedPayload("An internal error occurred during lock-in."));
        }
    }

    public async Task ForceResolve(string joinCode)
    {
        try
        {
            var result = await planningSvc.ForceResolveAsync(joinCode, Context.UserIdentifier!);
            logger.LogInformation("ForceResolve: triggered by user={UserId}", Context.UserIdentifier);
            await roundOrchestrator.ResolveAndAdvanceAsync(Guid.Parse(result.EncounterId), result.SessionId);
        }
        catch (GameActionException ex) when (ex.IsActionRejected)
        {
            await Clients.Caller.SendAsync(HubEvents.Events.ActionRejected, new ActionRejectedPayload(ex.Message));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled error in ForceResolve for joinCode={JoinCode}, user={UserId}", joinCode, Context.UserIdentifier);
            await Clients.Caller.SendAsync(HubEvents.Events.ActionRejected, new ActionRejectedPayload("An internal error occurred during force resolve."));
        }
    }

    /// <param name="profileId">Combat profile preset; null or empty means the default enemy profile.</param>
    /// <param name="hidden">Hidden from the party (3C.3, SPRINT_3C H2); only in a fogged encounter.</param>
    public async Task AddMonster(string joinCode, string monsterName, bool isAiControlled, string? profileId, bool hidden)
    {
        logger.LogInformation("AddMonster hub: joinCode={JoinCode} userId={UserId} monsterName={MonsterName}", joinCode, Context.UserIdentifier, monsterName);
        try
        {
            var r = await encounterSvc.AddMonsterAsync(joinCode, Context.UserIdentifier!, monsterName, isAiControlled, profileId, hidden);
            logger.LogInformation("AddMonster hub: broadcasting MonsterAdded to session {SessionId}", r.SessionId);
            var added = new MonsterAddedPayload(r.MonsterDto, r.SpawnPosition);
            if (string.IsNullOrEmpty(r.EncounterId) && hidden) // staged Hidden: only the GM knows it's coming (3C.3)
                await Clients.Caller.SendAsync(HubEvents.Events.MonsterAdded, added);
            else if (string.IsNullOrEmpty(r.EncounterId)) // staged in the lobby: no encounter, no fog
                await broadcaster.ToSessionAsync(r.SessionId, HubEvents.Events.MonsterAdded, added);
            else
                await broadcaster.MonsterAddedAsync(r.SessionId, Guid.Parse(r.EncounterId), added);

            // Added mid-round (monsters can only be added during planning): an AI monster plans now.
            if (isAiControlled && !string.IsNullOrEmpty(r.EncounterId))
            {
                var lockIns = await aiPlanningSvc.PlanAndLockInAsync(Guid.Parse(r.EncounterId), r.MonsterDto.Id);
                await broadcaster.LockedInAsync(r.SessionId, lockIns.Select(l => new LockInNotice(l.CharacterName, l.IsParty)));
            }
        }
        catch (GameActionException ex) when (ex.IsActionRejected)
        {
            await Clients.Caller.SendAsync(HubEvents.Events.ActionRejected, new ActionRejectedPayload(ex.Message));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled error in AddMonster for joinCode={JoinCode}, user={UserId}", joinCode, Context.UserIdentifier);
            await Clients.Caller.SendAsync(HubEvents.Events.ActionRejected, new ActionRejectedPayload("An internal error occurred while adding the monster."));
        }
    }

    public async Task PlanEnemyAction(string joinCode, string combatantId, PlannedActionArray plannedAction)
    {
        logger.LogInformation("PlanEnemyAction hub: joinCode={JoinCode} userId={UserId} combatantId={CombatantId}", joinCode, Context.UserIdentifier, combatantId);
        try
        {
            await planningSvc.PlanEnemyActionAsync(joinCode, Context.UserIdentifier!, combatantId, plannedAction);
            // No broadcast — enemy plans are hidden from players.
        }
        catch (GameActionException ex) when (ex.IsActionRejected)
        {
            await Clients.Caller.SendAsync(HubEvents.Events.ActionRejected, new ActionRejectedPayload(ex.Message));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled error in PlanEnemyAction for joinCode={JoinCode}, user={UserId}", joinCode, Context.UserIdentifier);
            await Clients.Caller.SendAsync(HubEvents.Events.ActionRejected, new ActionRejectedPayload("An internal error occurred while planning enemy action."));
        }
    }

    public async Task LockInEnemies(string joinCode)
    {
        try
        {
            var result = await planningSvc.LockInEnemiesAsync(joinCode, Context.UserIdentifier!);

            logger.LogInformation("LockInEnemies: GM locked in enemies (allLockedIn={AllLockedIn})", result.AllLockedIn);
            await broadcaster.LockedInAsync(result.SessionId, [new LockInNotice(result.CharacterName, IsParty: false)]);

            if (result.AllLockedIn)
                await roundOrchestrator.ResolveAndAdvanceAsync(Guid.Parse(result.EncounterId), result.SessionId);
        }
        catch (GameActionException ex) when (ex.IsActionRejected)
        {
            await Clients.Caller.SendAsync(HubEvents.Events.ActionRejected, new ActionRejectedPayload(ex.Message));
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled error in LockInEnemies for joinCode={JoinCode}, user={UserId}", joinCode, Context.UserIdentifier);
            await Clients.Caller.SendAsync(HubEvents.Events.ActionRejected, new ActionRejectedPayload("An internal error occurred during enemy lock-in."));
        }
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        logger.LogInformation("Client disconnected: {ConnectionId}, error: {Error}", Context.ConnectionId, exception?.Message);
        await base.OnDisconnectedAsync(exception);
    }
}
