using RpgGame.Api.Contracts.Hub;

namespace RpgGame.Api.Services;

public class RoundOrchestrator(
    IResolutionService resolutionSvc,
    IEncounterService encounterSvc,
    IAiPlanningService aiPlanningSvc,
    IRedisGameState redisState,
    IPlanningTimer timer,
    IViewerBroadcaster broadcaster,
    ILogger<RoundOrchestrator> logger,
    PlaybackPacing? pacing = null) : IRoundOrchestrator
{
    private readonly PlaybackPacing _pacing = pacing ?? PlaybackPacing.Normal;

    /// <summary>
    /// Wait for clients to play the round back before the next phase starts (and its planning timer runs): as long as
    /// <see cref="PlaybackEstimate"/> says playback takes (÷ <see cref="PlaybackPacing.Speed"/>, which E2E raises). Tests
    /// turn it off.
    /// </summary>
    internal bool WaitForPlayback { get; init; } = true;

    public async Task ResolveAndAdvanceAsync(Guid encounterId, Guid sessionId)
    {
        timer.Cancel(encounterId);
        await broadcaster.ToSessionAsync(sessionId, HubEvents.Events.AllLockedIn, new AllLockedInPayload());

        logger.LogInformation("RoundOrchestrator: resolving encounter={EncounterId}", encounterId);
        var round = await resolutionSvc.ResolveRoundAsync(encounterId);
        var resolution = round.Payload;
        logger.LogInformation("RoundOrchestrator: resolved — {TickCount} ticks, {DefeatedCount} defeated, next round={NewRound}",
            resolution.Ticks.Count, resolution.DefeatedCombatantIds.Count, resolution.NewRoundNumber);

        // With fog of war, each viewer gets their own copy of the round (3C PR 2, SPRINT_3C V7).
        await broadcaster.ResolutionCompletedAsync(sessionId, round);

        if (WaitForPlayback) // let clients play the round back before the next phase
            await Task.Delay(_pacing.Wait(PlaybackEstimate.For(resolution)));

        // The GM ended the encounter while the round played back (SPRINT_H2_1 P5): it's over, and already announced.
        var stillActive = await redisState.GetActiveEncounterAsync(sessionId.ToString());
        if (stillActive?.EncounterId != encounterId.ToString())
        {
            logger.LogInformation("RoundOrchestrator: encounter={EncounterId} ended during playback; not advancing", encounterId);
            return;
        }

        var winningSide = EncounterEndCheck.Evaluate(resolution.UpdatedCombatants);
        if (winningSide is not null)
        {
            var finalRound = resolution.NewRoundNumber - 1;
            await encounterSvc.EndEncounterAsync(encounterId, winningSide, finalRound);
            await broadcaster.ToSessionAsync(sessionId, HubEvents.Events.EncounterEnded,
                new EncounterEndedPayload(encounterId, winningSide, finalRound));
            logger.LogInformation("RoundOrchestrator: encounter={EncounterId} ended after round {Round}, winner={WinningSide}",
                encounterId, finalRound, winningSide);
            return;
        }

        // Quick Battle turns the planning timer off; 0 seconds tells clients there's no countdown.
        var activeEncounter = stillActive;
        var timerSeconds = activeEncounter?.PlanningTimerEnabled == false ? 0 : GameConstants.PlanningTimerSeconds;

        var nextTimerAt = DateTimeOffset.UtcNow.AddSeconds(timerSeconds);
        await redisState.StartNextPlanningPhaseAsync(sessionId.ToString(), resolution.NewRoundNumber, nextTimerAt);

        await StartPlanningPhaseAsync(encounterId, sessionId, new PlanningPhaseStartedPayload(
            resolution.NewRoundNumber,
            timerSeconds,
            resolution.UpdatedCombatants,
            RulesWireMapping.ApCosts(activeEncounter?.CallOutAllowed == true)));
    }

    public async Task StartPlanningPhaseAsync(Guid encounterId, Guid sessionId, PlanningPhaseStartedPayload payload)
    {
        await broadcaster.PlanningPhaseStartedAsync(sessionId, encounterId, payload);
        logger.LogInformation("RoundOrchestrator: PlanningPhaseStarted sent for round {Round}", payload.RoundNumber);

        if (payload.PlanningTimerDurationSeconds > 0)
            timer.Start(encounterId, sessionId, payload.PlanningTimerDurationSeconds);

        // After PlanningPhaseStarted, which resets each client's lock-in list.
        var aiLockIns = await aiPlanningSvc.PlanAndLockInAsync(encounterId);
        await broadcaster.LockedInAsync(sessionId, aiLockIns.Select(l => new LockInNotice(l.CharacterName, l.IsParty)));

        // Combatants whose conditions stop them acting this round (Stunned) skip it: locked in with an empty plan
        // (3B.4 PR 3, SPRINT_3B4 C8). If that leaves nobody to wait for, the round resolves on its own.
        var skipped = await aiPlanningSvc.LockInUnableToActAsync(encounterId);
        await broadcaster.LockedInAsync(sessionId, (skipped?.LockedIn ?? []).Select(l => new LockInNotice(l.CharacterName, l.IsParty)));
        if (skipped is { AllLockedIn: true })
        {
            logger.LogInformation("RoundOrchestrator: nobody can act in round {Round}; resolving", payload.RoundNumber);
            await ResolveAndAdvanceAsync(encounterId, sessionId);
        }
    }
}
