namespace RpgGame.Api.Contracts.Hub;

/// <summary>
/// Returned to the caller of RejoinSession (H2.1, SPRINT_H2_1 R5): the session they're back in, and its battle if one is
/// on. Sent after a page reload or a reconnect, when the client already knows the join code.
/// </summary>
/// <param name="IsGm">The caller is the campaign's GM. False in Quick Battle, whose screen is the player view.</param>
/// <param name="Players">Everyone connected to the session, as JoinSession sends them.</param>
/// <param name="QuickBattlePresetId">The preset of the Quick Battle being fought; null otherwise.</param>
/// <param name="Encounter">The active encounter as the caller may see it; null when there's none (the lobby).</param>
public record RejoinSessionResult(
    string JoinCode,
    Guid CampaignId,
    Guid GameSessionId,
    bool IsGm,
    IReadOnlyList<PlayerPresenceChangedPayload> Players,
    string? QuickBattlePresetId,
    EncounterSnapshot? Encounter);

/// <summary>
/// The active encounter as it stands (SPRINT_H2_1 R5, R6), filtered for the viewer exactly as the broadcasts are: what
/// EncounterStarted and the current PlanningPhaseStarted would have told them, plus where the round is and what they had
/// already planned. No feed history.
/// </summary>
/// <param name="Started">The EncounterStarted fields (combatants with their HP now, the map with positions now).</param>
/// <param name="Planning">The current planning phase's fields (budgets, cooldowns, conditions, AP costs, intel). Its
/// <c>PlanningTimerDurationSeconds</c> is what's left of the timer (0: none).</param>
/// <param name="RoundPhase">"planning", or "between_rounds" while the round just resolved plays back (the next
/// PlanningPhaseStarted arrives as usual).</param>
/// <param name="PlanningTimerExpiresAt">When the planning timer runs out (ISO 8601); null without one.</param>
/// <param name="MyPlans">The caller's planned queues by combatant: their characters, and the GM's manual monsters.</param>
/// <param name="LockedInNames">Who has locked in this round; with fog of war, a player sees only their own side's.</param>
public record EncounterSnapshot(
    EncounterStartedPayload Started,
    PlanningPhaseStartedPayload Planning,
    string RoundPhase,
    string? PlanningTimerExpiresAt,
    Dictionary<string, PlannedActionArray> MyPlans,
    IReadOnlyList<string> LockedInNames);
