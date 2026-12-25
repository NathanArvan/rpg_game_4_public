using Microsoft.EntityFrameworkCore;
using RpgGame.Api.CombatProfiles;
using RpgGame.Api.Conditions;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Models;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;
using RpgGame.Rules;
using System.Text.Json;

namespace RpgGame.Api.Services;

public class PlanningService(AppDbContext db, IRedisGameState redisState, ILogger<PlanningService> logger) : IPlanningService
{
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public async Task<PlanActionResult> PlanActionAsync(string joinCode, string userId, PlannedActionArray action, string? combatantId = null)
    {
        var gameSession = await db.GameSessions.FirstOrDefaultAsync(s => s.JoinCode == joinCode)
            ?? throw new GameActionException("Invalid join code.", isActionRejected: true);

        var sessionIdStr = gameSession.Id.ToString();
        var activeEncounter = await redisState.GetActiveEncounterAsync(sessionIdStr)
            ?? throw new GameActionException("No active encounter.", isActionRejected: true);

        if (activeEncounter.RoundPhase != "planning")
            throw new GameActionException("Not in planning phase.", isActionRejected: true);

        var combatantRef = ResolveOwnedCombatant(activeEncounter, userId, combatantId);

        if (await redisState.IsDefeatedAsync(activeEncounter.EncounterId, combatantRef.Id))
            throw new GameActionException(
                await TargetStatusAsync(activeEncounter, combatantRef.Id) == CombatantStatus.Escaped ? "You have left the battle." : "You are defeated.",
                isActionRejected: true);

        // Fog of war (3C, SPRINT_3C V9): plan against what this player knows. Anyone else is an unknown target, and
        // unseen enemies don't block planned paths (at resolution they do, as always).
        var view = activeEncounter.FogOfWar ? await PlannerViewAsync(activeEncounter, userId) : null;
        var apSpent = await ValidateAndStorePlan(action, combatantRef.Id, activeEncounter, view);

        logger.LogInformation("PlanAction: user={UserId} combatant={CombatantId} actions={Actions} ap={ApSpent}",
            userId, combatantRef.Id, Describe(action), apSpent);
        return new PlanActionResult(true);
    }

    public async Task<LockInResult> LockInAsync(string joinCode, string userId)
    {
        var gameSession = await db.GameSessions.FirstOrDefaultAsync(s => s.JoinCode == joinCode)
            ?? throw new GameActionException("Invalid join code.", isActionRejected: true);

        var sessionIdStr = gameSession.Id.ToString();
        var activeEncounter = await redisState.GetActiveEncounterAsync(sessionIdStr)
            ?? throw new GameActionException("No active encounter.", isActionRejected: true);

        if (activeEncounter.RoundPhase != "planning")
            throw new GameActionException("Not in planning phase.", isActionRejected: true);

        var encounterId = activeEncounter.EncounterId;
        var owned = OwnedCombatants(activeEncounter, userId);
        if (owned.Count == 0)
            throw new GameActionException("You are not in this encounter.", isActionRejected: true);

        // Lock in every living character you control. At least one must have a plan; the rest defend.
        // Those who can't act this round (Stunned, 3B.4 PR 3) were locked in when the phase opened.
        var living = new List<CombatantRef>();
        bool anyCantAct = false;
        foreach (var c in owned)
        {
            if (await redisState.IsDefeatedAsync(encounterId, c.Id)) continue;
            if (CantActReason(await LoadBudgetAsync(encounterId, c.Id), "") is not null) { anyCantAct = true; continue; }
            living.Add(c);
        }
        // Everyone you control skips this round: nothing to lock in (they already are), so not an error.
        if (living.Count == 0 && anyCantAct)
            return new LockInResult(gameSession.Id, "", "", false, encounterId, []);

        var unplanned = new List<CombatantRef>();
        foreach (var c in living)
            if (!await redisState.HasPlannedActionAsync(encounterId, c.Id)) unplanned.Add(c);

        // With the stamina rules an empty plan is a rest, so locking in without one is fine (SPRINT_STAMINA_PROTOTYPE T8).
        if (living.Count == 0 || (unplanned.Count == living.Count && !activeEncounter.StaminaRules))
            throw new GameActionException("You must plan an action before locking in.", isActionRejected: true);

        var defendJson = JsonSerializer.Serialize(
            StaminaMode.DefaultPlan(activeEncounter.StaminaRules), _jsonOptions);
        foreach (var c in unplanned)
            await redisState.SetPlannedActionAsync(encounterId, c.Id, defendJson);

        if (living.Count == 1)
            await redisState.AddLockedInAsync(encounterId, living[0].Id);
        else
            await redisState.AddLockedInBatchAsync(encounterId, living.Select(c => c.Id));

        var allLockedIn = await AreAllLivingCombatantsLockedIn(activeEncounter);
        var names = new List<string>();
        foreach (var c in living)
            names.Add(await GetCombatantCharacterName(encounterId, c.Id));

        logger.LogInformation("LockIn: user={UserId} combatants={Names} allLockedIn={AllLockedIn} totalCombatants={Total}",
            userId, string.Join(", ", names), allLockedIn, activeEncounter.Combatants.Count);
        return new LockInResult(gameSession.Id, living[0].Id, names[0], allLockedIn, encounterId, names);
    }

    /// <summary>The player characters this user controls (several in Quick Battle, one otherwise).</summary>
    private static List<CombatantRef> OwnedCombatants(ActiveEncounterEntry encounter, string userId) =>
        encounter.Combatants.Where(c => c.UserId == userId && c.CombatantType == "player").ToList();

    private static CombatantRef ResolveOwnedCombatant(ActiveEncounterEntry encounter, string userId, string? combatantId)
    {
        var owned = OwnedCombatants(encounter, userId);
        if (owned.Count == 0)
            throw new GameActionException("You are not in this encounter.", isActionRejected: true);

        if (combatantId is null)
        {
            if (owned.Count > 1)
                throw new GameActionException("You control several characters; say which one this action is for.", isActionRejected: true);
            return owned[0];
        }

        return owned.FirstOrDefault(c => c.Id == combatantId)
            ?? throw new GameActionException("You don't control that combatant.", isActionRejected: true);
    }

    public async Task<ForceResolveResult> ForceResolveAsync(string joinCode, string gmUserId)
    {
        var gameSession = await db.GameSessions.FirstOrDefaultAsync(s => s.JoinCode == joinCode)
            ?? throw new GameActionException("Invalid join code.", isActionRejected: true);

        var member = await db.CampaignMembers
            .FirstOrDefaultAsync(m => m.CampaignId == gameSession.CampaignId && m.UserId == gmUserId);

        if (member is null || member.Role != CampaignRole.Gm)
            throw new GameActionException("Only the GM can force resolve.", isActionRejected: true);

        var sessionIdStr = gameSession.Id.ToString();
        var activeEncounter = await redisState.GetActiveEncounterAsync(sessionIdStr)
            ?? throw new GameActionException("No active encounter.", isActionRejected: true);

        var encounterId = activeEncounter.EncounterId;
        var defendAction = JsonSerializer.Serialize(
            StaminaMode.DefaultPlan(activeEncounter.StaminaRules), _jsonOptions);

        var missingCombatantIds = new List<string>();
        foreach (var combatant in activeEncounter.Combatants)
        {
            if (await redisState.IsDefeatedAsync(encounterId, combatant.Id)) continue;
            if (!await redisState.HasPlannedActionAsync(encounterId, combatant.Id))
                await redisState.SetPlannedActionAsync(encounterId, combatant.Id, defendAction);
            if (!await redisState.IsLockedInAsync(encounterId, combatant.Id))
                missingCombatantIds.Add(combatant.Id);
        }

        if (missingCombatantIds.Count > 0)
            await redisState.AddLockedInBatchAsync(encounterId, missingCombatantIds);

        return new ForceResolveResult(gameSession.Id, true, encounterId);
    }

    /// <summary>
    /// Validates a whole action queue (3B.2) and stores it, replacing any earlier plan. An empty
    /// queue clears the plan. Targets are checked here; the AP budget and the shared movement
    /// budget come from <see cref="PlanValidator"/>, the same rules the resolver applies.
    /// </summary>
    /// <returns>AP the stored queue costs.</returns>
    /// <param name="view">What the planner knows (fog of war, 3C V9, S5); null = everything.</param>
    private async Task<int> ValidateAndStorePlan(
        PlannedActionArray action,
        string combatantId,
        ActiveEncounterEntry activeEncounter,
        PlannerView? view = null)
    {
        var known = view?.Known;
        var encounterId = activeEncounter.EncounterId;

        // AP budget, movement range and abilities come from the combatant's combat profile (3B.1–3B.3), the budgets
        // changed by its conditions (3B.4 PR 3).
        var budget = await LoadBudgetAsync(encounterId, combatantId);
        if (CantActReason(budget, await GetCombatantCharacterName(encounterId, combatantId)) is { } cantAct)
            throw new GameActionException(cantAct, isActionRejected: true);
        var rulesProfile = budget.Profile;

        if (action.Actions is not { Count: > 0 })
        {
            await redisState.ClearPlannedActionAsync(encounterId, combatantId);
            return 0;
        }

        foreach (var entry in action.Actions)
            await ValidateActionEntry(entry, combatantId, activeEncounter, known, view?.Seen);

        // The map matters for moves (bounds and the starting cell), including abilities that move (Dash, Charge; checked
        // against the profile below), and for Channeling where the queue starts (budgets, abilities that need it, 3M.5).
        var hasMove = action.Actions.Any(e => e.Type is "move" or "disengage" or "ability" or "escape");
        var map = await redisState.GetMapAsync(encounterId);
        if (map is null && hasMove)
            throw new GameActionException("Map data not found.", isActionRejected: true);

        var queue = action.Actions.Select(e => RulesWireMapping.ToPlannedAction(e)!).ToList();
        GridPosition? start = map is not null && map.Positions.TryGetValue(combatantId, out var current)
            ? new GridPosition(current.X, current.Y)
            : null;

        var cooldowns = queue.Any(a => a.Type == ActionType.Ability)
            ? await redisState.GetCooldownsAsync(encounterId, combatantId) ?? []
            : [];
        // Where the planner thinks everyone is: the combatants they see where they stand, enemies known from intel where they
        // were last seen or reported (3C S5).
        var positions = map?.Positions
            .Where(kv => view is null || view.Seen.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => new GridPosition(kv.Value.X, kv.Value.Y));
        if (positions is not null && view is not null)
            foreach (var (id, cell) in view.IntelCells) positions.TryAdd(id, cell);
        var check = PlanValidator.Validate(start, rulesProfile, queue,
            map?.ToBattleMap() ?? BattleMap.Open(1, 1), activeEncounter.Rules, cooldowns: cooldowns, positions: positions, conditions: budget.Conditions,
            callOutAllowed: activeEncounter.CallOutAllowed);
        if (!check.IsValid)
            throw new GameActionException(check.Error!, isActionRejected: true);

        foreach (var entry in queue.Where(a => a.Type == ActionType.Ability))
            await ValidateAbilityTargets(entry, rulesProfile.FindAbility(entry.AbilityId)!, combatantId, activeEncounter, known, view?.Seen);

        await redisState.SetPlannedActionAsync(encounterId, combatantId, JsonSerializer.Serialize(action, _jsonOptions));
        return check.ApSpent;
    }

    /// <summary>A combatant's profile and its conditions at the start of this planning phase (3B.4 PR 3).</summary>
    private sealed record Budget(CombatProfile Profile, IReadOnlyList<ActiveCondition> Conditions);

    private async Task<Budget> LoadBudgetAsync(string encounterId, string combatantId)
    {
        var combatantGuid = GuidParser.TryParse(combatantId);
        var profile = combatantGuid is null
            ? null
            : await db.EncounterCombatants
                .AsNoTracking()
                .Where(c => c.Id == combatantGuid.Value)
                .Select(c => c.Profile)
                .FirstOrDefaultAsync();
        var conditions = await redisState.GetConditionsAsync(encounterId, combatantId) ?? [];
        return new Budget(CombatProfileMapping.ToRules(profile), conditions.Select(ConditionMapping.ToRules).ToList());
    }

    /// <summary>
    /// Why the combatant skips this round (SPRINT_3B4 C8), or null if it can act: a condition blocks every action
    /// (Stunned), or its conditions leave it no AP.
    /// </summary>
    internal static string? CantActReason(CombatProfile profile, IReadOnlyList<ActiveCondition> conditions, string name) =>
        ConditionMath.BlockingCondition(conditions, BlockKind.All) is { } stun
            ? $"{name} is {stun.Definition.Name} and can't act this round."
            : ConditionMath.EffectiveMaxAp(profile, conditions) == 0
                ? $"{name} has no AP this round and can't act."
                : null;

    private static string? CantActReason(Budget budget, string name) => CantActReason(budget.Profile, budget.Conditions, name);

    private static string Describe(PlannedActionArray action) =>
        action.Actions is { Count: > 0 } ? string.Join(",", action.Actions.Select(a => a.Type)) : "(cleared)";

    /// <summary>Per-entry checks that don't depend on the rest of the queue.</summary>
    private async Task ValidateActionEntry(
        PlannedActionEntry entry,
        string combatantId,
        ActiveEncounterEntry activeEncounter,
        IReadOnlySet<string>? known,
        IReadOnlySet<string>? seen)
    {
        switch (entry.Type)
        {
            case "move":
            case "disengage": // a move that provokes no opportunity attacks (3B.6)
                if (entry.TargetCell is null)
                    throw new GameActionException("Move action requires a target cell.", isActionRejected: true);
                break;

            case "melee_attack":
            case "ranged_attack":
                if (string.IsNullOrEmpty(entry.TargetCombatantId))
                    throw new GameActionException("Attack action requires a target combatant ID.", isActionRejected: true);

                if (entry.TargetCombatantId == combatantId)
                    throw new GameActionException("You cannot target yourself.", isActionRejected: true);

                FindTarget(activeEncounter, entry.TargetCombatantId, known);

                // A downed or stable target can still be attacked: a hit finishes it off (3B.5). One known only from intel
                // (3C S5) isn't checked: the planner can't know it died, and the resolver wastes the attack.
                if (seen is null || seen.Contains(entry.TargetCombatantId))
                    RefuseGone(await TargetStatusAsync(activeEncounter, entry.TargetCombatantId));
                break;

            case "stabilize":
            {
                if (string.IsNullOrEmpty(entry.TargetCombatantId))
                    throw new GameActionException("Stabilize requires a target combatant ID.", isActionRejected: true);
                if (entry.TargetCombatantId == combatantId)
                    throw new GameActionException("You cannot stabilize yourself.", isActionRejected: true);

                var target = FindTarget(activeEncounter, entry.TargetCombatantId, known);
                var self = activeEncounter.Combatants.FirstOrDefault(c => c.Id == combatantId);
                if (self is not null && self.CombatantType != target.CombatantType)
                    throw new GameActionException("You can only stabilize an ally.", isActionRejected: true);
                // Only someone already bleeding out: going down mid-round can't be planned for.
                if (await TargetStatusAsync(activeEncounter, entry.TargetCombatantId) != CombatantStatus.Downed)
                    throw new GameActionException("Only a downed ally can be stabilized.", isActionRejected: true);
                break;
            }

            case "defend":
            case "escape": // no target; the edge and the queue's order are PlanValidator's (SPRINT_H2_2 E3)
            case "call_out": // no target; allowed only in "callout" encounters (PlanValidator, 3C.2)
                break;

            case "ability":
                // Loadout, cooldown, AP and target shape are checked with the whole queue
                // (PlanValidator); the targets' sides and statuses in ValidateAbilityTargets.
                if (string.IsNullOrEmpty(entry.AbilityId))
                    throw new GameActionException("Ability action requires an ability ID.", isActionRejected: true);
                break;

            default:
                throw new GameActionException($"Unknown action type: {entry.Type}", isActionRejected: true);
        }
    }

    /// <summary>
    /// The chosen targets of an ability entry (3B.3): each must be in the encounter, not dead, and
    /// on the side the ability's filter allows. Sides come from <see cref="CombatantRef.CombatantType"/>,
    /// the same split the rules engine's teams use. Range is checked at resolution.
    /// </summary>
    private async Task ValidateAbilityTargets(
        PlannedAction entry, AbilityDefinition ability, string combatantId, ActiveEncounterEntry activeEncounter,
        IReadOnlySet<string>? known, IReadOnlySet<string>? seen)
    {
        var self = activeEncounter.Combatants.FirstOrDefault(c => c.Id == combatantId);
        var targetIds = entry.TargetCombatantIds ?? (entry.TargetCombatantId is { } one ? [one] : []);
        foreach (var targetId in targetIds)
        {
            var target = FindTarget(activeEncounter, targetId, known);

            bool isSelf = targetId == combatantId;
            bool sameSide = self is null || self.CombatantType == target.CombatantType;
            bool allowed = ability.Targeting.Filter switch
            {
                TargetFilter.Enemy => !sameSide,
                TargetFilter.Ally or TargetFilter.DownedAlly => sameSide && (!isSelf || ability.Targeting.IncludeSelf),
                _ => !isSelf || ability.Targeting.IncludeSelf,
            };
            if (!allowed)
                throw new GameActionException(ability.Targeting.Filter switch
                {
                    TargetFilter.Enemy when isSelf => $"You cannot target yourself with {ability.Name}.",
                    TargetFilter.Enemy => $"{ability.Name} can only target enemies.",
                    _ when isSelf => $"You cannot target yourself with {ability.Name}.",
                    _ => $"{ability.Name} can only target allies.",
                }, isActionRejected: true);

            // Known only from intel (3C S5): its status is the planner's guess, so it isn't checked.
            if (seen is not null && !seen.Contains(targetId)) continue;
            var status = await TargetStatusAsync(activeEncounter, targetId);
            RefuseGone(status);
            if (ability.Targeting.Filter == TargetFilter.DownedAlly && status != CombatantStatus.Downed)
                throw new GameActionException($"{ability.Name} can only target a downed ally.", isActionRejected: true);
        }
    }

    /// <summary>
    /// A planned target: in the encounter and, with fog of war, known to the planner (3C V9). Both failures read the same,
    /// so probing ids reveals nothing.
    /// </summary>
    private static CombatantRef FindTarget(ActiveEncounterEntry activeEncounter, string targetId, IReadOnlySet<string>? known) =>
        (known is null || known.Contains(targetId)
            ? activeEncounter.Combatants.FirstOrDefault(c => c.Id == targetId)
            : null)
        ?? throw new GameActionException(UnknownTarget, isActionRejected: true);

    internal const string UnknownTarget = "Unknown target.";

    /// <summary>
    /// What a planner knows (3C V9, S5). <paramref name="Seen"/>: every ally and the enemies they see now. <paramref name="Known"/>:
    /// those plus enemies with intel from the last resolution, at the cells in <paramref name="IntelCells"/>.
    /// </summary>
    private sealed record PlannerView(IReadOnlySet<string> Seen, IReadOnlySet<string> Known, IReadOnlyDictionary<string, GridPosition> IntelCells);

    /// <summary>What a player knows at the start of the round (3C V9, S5); null for the GM (everything).</summary>
    private async Task<PlannerView?> PlannerViewAsync(ActiveEncounterEntry activeEncounter, string userId)
    {
        var encounterGuid = GuidParser.TryParse(activeEncounter.EncounterId);
        if (encounterGuid is null) return null;
        var state = (await EncounterStateLoader.LoadAsync(db, redisState, encounterGuid.Value)).ToRulesState();
        var viewer = ViewerScope.ViewerFor(activeEncounter, userId);
        if (PlanningViewFilter.KnownIds(state, viewer) is not { } seen) return null;

        var intel = (await redisState.GetIntelAsync(activeEncounter.EncounterId) ?? []).GetValueOrDefault(viewer.IntelKey) ?? [];
        var intelCells = intel
            .Where(e => !seen.Contains(e.CombatantId) && IntelTracker.Targetable(e, activeEncounter.RoundNumber))
            .ToDictionary(e => e.CombatantId, e => new GridPosition(e.Cell.X, e.Cell.Y));
        var known = new HashSet<string>(seen, StringComparer.Ordinal);
        known.UnionWith(intelCells.Keys);
        return new PlannerView(seen, known, intelCells);
    }

    private const string TargetLeft = "That combatant has left the battle.";

    /// <summary>Nobody can target the dead, or someone who escaped (SPRINT_H2_2 E4).</summary>
    private static void RefuseGone(CombatantStatus status)
    {
        if (status == CombatantStatus.Dead) throw new GameActionException("Target is already defeated.", isActionRejected: true);
        if (status == CombatantStatus.Escaped) throw new GameActionException(TargetLeft, isActionRejected: true);
    }

    private async Task<CombatantStatus> TargetStatusAsync(ActiveEncounterEntry activeEncounter, string targetId) =>
        (await EncounterStateLoader.LoadStatusAsync(redisState, activeEncounter.EncounterId, targetId)).Status;

    public async Task<PlanActionResult> PlanEnemyActionAsync(string joinCode, string gmUserId, string combatantId, PlannedActionArray action)
    {
        var gameSession = await db.GameSessions.FirstOrDefaultAsync(s => s.JoinCode == joinCode)
            ?? throw new GameActionException("Invalid join code.", isActionRejected: true);

        var member = await db.CampaignMembers
            .FirstOrDefaultAsync(m => m.CampaignId == gameSession.CampaignId && m.UserId == gmUserId);

        if (member is null || member.Role != CampaignRole.Gm)
            throw new GameActionException("Only the GM can plan enemy actions.", isActionRejected: true);

        logger.LogInformation("PlanEnemyAction: GM validated, encounterId lookup for session={SessionId}", gameSession.Id);

        var sessionIdStr = gameSession.Id.ToString();
        var activeEncounter = await redisState.GetActiveEncounterAsync(sessionIdStr)
            ?? throw new GameActionException("No active encounter.", isActionRejected: true);

        logger.LogInformation("PlanEnemyAction: phase={Phase} encounterId={EncounterId} combatantCount={Count}",
            activeEncounter.RoundPhase, activeEncounter.EncounterId, activeEncounter.Combatants.Count);

        if (activeEncounter.RoundPhase != "planning")
            throw new GameActionException("Not in planning phase.", isActionRejected: true);

        var combatantRef = activeEncounter.Combatants.FirstOrDefault(c => c.Id == combatantId);
        if (combatantRef is null)
        {
            logger.LogWarning("PlanEnemyAction: combatant {CombatantId} not found in encounter. Known ids: {KnownIds}",
                combatantId, string.Join(", ", activeEncounter.Combatants.Select(c => c.Id)));
            throw new GameActionException("Combatant not found.", isActionRejected: true);
        }

        logger.LogInformation("PlanEnemyAction: combatant found, type={CombatantType}", combatantRef.CombatantType);

        if (combatantRef.CombatantType != "monster")
            throw new GameActionException("This method is only for monster combatants.", isActionRejected: true);

        if (await redisState.IsDefeatedAsync(activeEncounter.EncounterId, combatantId))
            throw new GameActionException(
                await TargetStatusAsync(activeEncounter, combatantId) == CombatantStatus.Escaped ? TargetLeft : "That combatant is defeated.",
                isActionRejected: true);

        var apSpent = await ValidateAndStorePlan(action, combatantId, activeEncounter);

        logger.LogInformation("PlanEnemyAction: gm={GmUserId} combatant={CombatantId} actions={Actions} ap={ApSpent} — stored",
            gmUserId, combatantId, Describe(action), apSpent);
        return new PlanActionResult(true);
    }

    public async Task<LockInResult> LockInEnemiesAsync(string joinCode, string gmUserId)
    {
        var gameSession = await db.GameSessions.FirstOrDefaultAsync(s => s.JoinCode == joinCode)
            ?? throw new GameActionException("Invalid join code.", isActionRejected: true);

        var member = await db.CampaignMembers
            .FirstOrDefaultAsync(m => m.CampaignId == gameSession.CampaignId && m.UserId == gmUserId);

        if (member is null || member.Role != CampaignRole.Gm)
            throw new GameActionException("Only the GM can lock in enemies.", isActionRejected: true);

        var sessionIdStr = gameSession.Id.ToString();
        var activeEncounter = await redisState.GetActiveEncounterAsync(sessionIdStr)
            ?? throw new GameActionException("No active encounter.", isActionRejected: true);

        if (activeEncounter.RoundPhase != "planning")
            throw new GameActionException("Not in planning phase.", isActionRejected: true);

        var encounterId = activeEncounter.EncounterId;
        var defendActionJson = JsonSerializer.Serialize(
            StaminaMode.DefaultPlan(activeEncounter.StaminaRules), _jsonOptions);

        var monsterIds = new List<string>();
        foreach (var combatant in activeEncounter.Combatants)
        {
            if (combatant.CombatantType != "monster") continue;
            if (await redisState.IsDefeatedAsync(encounterId, combatant.Id))
            {
                logger.LogInformation("LockInEnemies: skipping defeated monster {MonsterId}", combatant.Id);
                continue;
            }
            monsterIds.Add(combatant.Id);
            var hasAction = await redisState.HasPlannedActionAsync(encounterId, combatant.Id);
            logger.LogInformation("LockInEnemies: monster {MonsterId} — hasAction={HasAction}", combatant.Id, hasAction);
            if (!hasAction)
                await redisState.SetPlannedActionAsync(encounterId, combatant.Id, defendActionJson);
        }

        if (monsterIds.Count > 0)
            await redisState.AddLockedInBatchAsync(encounterId, monsterIds);

        var allLockedIn = await AreAllLivingCombatantsLockedIn(activeEncounter);

        logger.LogInformation("LockInEnemies: gm={GmUserId} monsters={MonsterCount} allLockedIn={AllLockedIn}",
            gmUserId, monsterIds.Count, allLockedIn);
        return new LockInResult(gameSession.Id, "", "GM", allLockedIn, encounterId);
    }

    private async Task<bool> AreAllLivingCombatantsLockedIn(ActiveEncounterEntry activeEncounter)
    {
        var encounterId = activeEncounter.EncounterId;
        foreach (var combatant in activeEncounter.Combatants)
        {
            if (await redisState.IsDefeatedAsync(encounterId, combatant.Id)) continue;
            if (!await redisState.IsLockedInAsync(encounterId, combatant.Id)) return false;
        }
        return true;
    }

    private async Task<string> GetCombatantCharacterName(string encounterId, string combatantId)
    {
        var combatantGuid = GuidParser.TryParse(combatantId);
        var encounterGuid = GuidParser.TryParse(encounterId);
        if (combatantGuid is null || encounterGuid is null) return "Unknown";

        var dbCombatant = await db.EncounterCombatants
            .FirstOrDefaultAsync(c => c.Id == combatantGuid.Value && c.EncounterId == encounterGuid.Value);

        return dbCombatant?.CharacterName ?? "Unknown";
    }
}
