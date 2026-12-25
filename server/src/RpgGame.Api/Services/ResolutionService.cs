using Microsoft.EntityFrameworkCore;
using RpgGame.Api.Conditions;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Models;
using RpgGame.Api.Reports;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;
using RpgGame.Rules;
using System.Text.Json;

namespace RpgGame.Api.Services;

/// <summary>
/// Adapter between persistence (EF + Redis) and the pure rules engine. Loads the round's state,
/// maps it into <see cref="EncounterState"/> and plans, runs <see cref="RoundResolver"/>, maps the
/// <see cref="RoundOutcome"/> back to hub contracts, and persists the results.
/// No game rules live here — only data seeding defaults, mapping, feed text and I/O.
/// </summary>
public class ResolutionService(
    AppDbContext db,
    IRedisGameState redisState,
    IDiceRoller dice,
    ILogger<ResolutionService> logger) : IResolutionService
{
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public async Task<ResolvedRound> ResolveRoundAsync(Guid encounterId)
    {
        logger.LogInformation("ResolveRound: START for encounter={EncounterId}", encounterId);

        // ----- Load -----

        var loaded = await EncounterStateLoader.LoadAsync(db, redisState, encounterId);
        var encounter = loaded.Encounter;
        var mapEntry = loaded.Map;
        var records = loaded.Records;
        logger.LogInformation("ResolveRound: loaded {CombatantCount} combatants", records.Count);

        var sessionIdStr = encounter.GameSessionId.ToString();
        var encounterIdStr = encounterId.ToString();

        var plannedActionsJson = await redisState.GetAllPlannedActionsAsync(encounterIdStr);
        logger.LogInformation("ResolveRound: loaded {ActionCount} planned actions from Redis", plannedActionsJson.Count);

        var plans = MapPlans(plannedActionsJson, records);

        // ----- Resolve (pure) -----

        var activeEncounter = await redisState.GetActiveEncounterAsync(sessionIdStr);
        var roundNumber = activeEncounter?.RoundNumber ?? 1;

        var state = loaded.ToRulesState();
        // Seeded test dice (Dice:Seed) start afresh each round, so a round's rolls don't depend on earlier ones.
        var roundDice = dice is RoundSeededDice seeded ? seeded.ForRound(roundNumber) : dice;
        var outcome = RoundResolver.Resolve(state, plans, roundDice, activeEncounter?.Rules);
        logger.LogInformation("ResolveRound: {TickCount} tick(s) resolved, {DefeatedCount} defeated this round",
            outcome.Ticks.Count, outcome.DefeatedThisRound.Count);

        var finalStates = outcome.Next.Combatants.ToDictionary(c => c.Id);
        var conditionLookup = ConditionLookup(records);
        var finalConditions = finalStates.ToDictionary(kv => kv.Key, kv => ToStored(kv.Value.Conditions, conditionLookup));

        // ----- Build payload -----

        var newRoundNumber = roundNumber + 1;
        var builder = new ResolutionPayloadBuilder(records, conditionLookup, state, outcome, encounter.Combatants.ToList(),
            finalConditions, newRoundNumber, activeEncounter?.Rules);
        var payload = builder.Build();
        var tickResults = payload.Ticks.ToList();

        // ----- Persist -----

        // Write GameEvents to DB BEFORE Redis mutations
        var events = BuildGameEvents(encounterId, tickResults);
        events.AddRange(outcome.UnusedReactions.Select(u => new GameEvent
        {
            Id = Guid.NewGuid(),
            EncounterId = encounterId,
            OccurredAt = DateTimeOffset.UtcNow,
            EventType = "reaction_unused",
            Payload = JsonSerializer.Serialize(new { u.CombatantId, u.AbilityId }, _jsonOptions),
        }));
        events.AddRange(outcome.PeriodicEffects.Select(p => new GameEvent
        {
            Id = Guid.NewGuid(),
            EncounterId = encounterId,
            OccurredAt = DateTimeOffset.UtcNow,
            EventType = p.Kind == PeriodicKind.Heal ? "periodic_heal" : "periodic_damage",
            Payload = JsonSerializer.Serialize(new { p.CombatantId, p.ConditionId, p.Amount, NewHp = p.HpAfter }, _jsonOptions),
        }));
        logger.LogInformation("ResolveRound: writing {EventCount} GameEvents to DB", events.Count);
        db.GameEvents.AddRange(events);

        // The round's numbers for the battle report (H2.2b, SPRINT_H2_2B P1), and the round the encounter is now in, so a
        // battle the GM ends says which round it reached (P4).
        var sightings = new Lazy<RoundSightings>(() => RoundSightings.Build(state, outcome));
        db.EncounterRoundStats.Add(new EncounterRoundStats
        {
            EncounterId = encounterId,
            RoundNumber = roundNumber,
            Stats = StoredRoundStats.Of(state, outcome, encounter.FogOfWar ? sightings.Value : null, activeEncounter?.Rules).ToJson(),
        });
        if (roundNumber == 1) encounter.SetupHash = SetupHash.Of(encounter, state, activeEncounter?.StaminaRules == true);
        encounter.RoundNumber = newRoundNumber;
        await db.SaveChangesAsync();
        logger.LogInformation("ResolveRound: DB write complete");

        foreach (var (combatantId, record) in records)
        {
            var newHp = finalStates[combatantId].Hp;
            if (newHp != record.StartingHp)
                await redisState.SetHpAsync(record.HpKey, newHp);
        }

        foreach (var combatantId in outcome.DefeatedThisRound)
            await redisState.MarkDefeatedAsync(encounterIdStr, combatantId);

        // Escaped (SPRINT_H2_2 E5): out of the fight like the defeated; the status below says how.
        var escaped = outcome.Next.Combatants
            .Where(c => c.Status == CombatantStatus.Escaped && records[c.Id].State.Status != CombatantStatus.Escaped)
            .Select(c => c.Id).ToList();
        foreach (var combatantId in escaped)
            await redisState.MarkDefeatedAsync(encounterIdStr, combatantId);

        // Healed back up (3B.3): out of the defeated set and the status hash, so they plan,
        // lock in and count as standing again from the next round.
        foreach (var combatantId in outcome.RevivedThisRound)
            await redisState.ReviveAsync(encounterIdStr, combatantId);

        // Statuses beyond standing (3B.5): write any that changed, including bleedout countdowns.
        foreach (var final in outcome.Next.Combatants)
        {
            var before = records[final.Id].State;
            if (final.Status == CombatantStatus.Standing) continue;
            if (final.Status == before.Status && final.BleedoutRoundsLeft == before.BleedoutRoundsLeft) continue;
            await redisState.SetStatusAsync(encounterIdStr, final.Id,
                new CombatantStatusEntry(RulesWireMapping.ToWire(final.Status), final.BleedoutRoundsLeft));
        }

        // Ability cooldowns (3B.3): write only the ones that changed.
        foreach (var final in outcome.Next.Combatants)
        {
            var before = records[final.Id].State.Cooldowns;
            bool same = before.Count == final.Cooldowns.Count
                && before.All(kv => final.Cooldowns.TryGetValue(kv.Key, out var v) && v == kv.Value);
            if (!same)
                await redisState.SetCooldownsAsync(encounterIdStr, final.Id, final.Cooldowns);
        }

        // Conditions (3B.4): write only the ones that changed.
        foreach (var final in outcome.Next.Combatants)
        {
            if (final.Conditions.SequenceEqual(records[final.Id].State.Conditions)) continue;
            await redisState.SetConditionsAsync(encounterIdStr, final.Id, finalConditions[final.Id]);
        }

        // Stamina (SPRINT_STAMINA_PROTOTYPE P3): null without the stamina rules, so nothing is written then.
        foreach (var final in outcome.Next.Combatants)
        {
            var before = records[final.Id].State;
            if (final.Stamina is { } stamina && (stamina != before.Stamina || final.SteadyRounds != before.SteadyRounds))
                await redisState.SetStaminaAsync(encounterIdStr, final.Id, new StaminaEntry(stamina, final.SteadyRounds));
        }

        // Hidden (3C.3, SPRINT_3C H10): the set as the round left it, written only when it changed.
        var hiddenBefore = records.Values.Where(r => r.State.Hidden).Select(r => r.State.Id).ToHashSet();
        var hiddenAfter = outcome.Next.Combatants.Where(c => c.Hidden).Select(c => c.Id).ToList();
        if (!hiddenBefore.SetEquals(hiddenAfter))
            await redisState.SetHiddenAsync(encounterIdStr, hiddenAfter);

        // Start from the stored map so entries the engine doesn't know about are kept as-is, and the terrain snapshot
        // (3M.2) is carried through.
        var positions = new Dictionary<string, Position>(mapEntry.Positions);
        foreach (var final in outcome.Next.Combatants)
            if (final.Position is { } p)
                positions[final.Id] = new Position(p.X, p.Y);
        foreach (var combatantId in escaped) positions.Remove(combatantId);

        await redisState.SetMapAsync(encounterIdStr, mapEntry with { Positions = positions });

        await redisState.ClearPlannedActionsAsync(encounterIdStr);
        await redisState.ClearLockedInAsync(encounterIdStr);

        // Last known enemy positions (3C.2, SPRINT_3C S4, S6): fogged encounters only, one list per viewer key.
        if (activeEncounter is { FogOfWar: true })
        {
            var intel = await redisState.GetIntelAsync(encounterIdStr) ?? [];
            foreach (var (key, sources) in ViewerScope.IntelKeys(activeEncounter))
            {
                var before = intel.GetValueOrDefault(key) ?? [];
                var after = IntelTracker.Update(before, sources, state, outcome, sightings.Value, roundNumber);
                if (!after.SequenceEqual(before))
                    await redisState.SetIntelAsync(encounterIdStr, key, after);
            }
        }

        // Transition to between_rounds — Hub will transition to planning after the broadcast delay
        if (activeEncounter is not null)
        {
            var betweenRounds = activeEncounter with { RoundPhase = "between_rounds", RoundNumber = newRoundNumber };
            await redisState.SetActiveEncounterAsync(sessionIdStr, betweenRounds);
        }

        logger.LogInformation("ResolveRound: COMPLETE — newRound={NewRound}, defeated={DefeatedIds}",
            newRoundNumber, string.Join(", ", outcome.DefeatedThisRound));
        return new ResolvedRound(payload, new ResolutionViews(payload, builder, state, outcome, sightings));
    }

    // ----- Inbound mapping -----

    /// <summary>
    /// Deserializes Redis plans in combatant order (the engine treats plan order as meaningful).
    /// Plans for ids that aren't combatants in this encounter are dropped; PlanningService never
    /// stores those. Unrecognized action types are dropped (PlanningService rejects them too).
    /// </summary>
    private Dictionary<string, IReadOnlyList<PlannedAction>> MapPlans(
        Dictionary<string, string> plannedActionsJson, Dictionary<string, CombatantRecord> records)
    {
        foreach (var unknown in plannedActionsJson.Keys.Where(id => !records.ContainsKey(id)))
            logger.LogWarning("ResolveRound: ignoring plan for unknown combatant {CombatantId}", unknown);

        // Plan order decides roll order, result order and same-Speed contested cells, so it follows the
        // combatants' creation order (records come in SortOrder), not the Redis hash: a hash of long
        // values iterates in hash order of its keys (random ids), which made rolls unrepeatable.
        var plans = new Dictionary<string, IReadOnlyList<PlannedAction>>();
        foreach (var combatantId in records.Keys)
        {
            if (!plannedActionsJson.TryGetValue(combatantId, out var actionJson)) continue;
            logger.LogDebug("ResolveRound: combatant={CombatantId} action={ActionJson}", combatantId, actionJson);
            var array = JsonSerializer.Deserialize<PlannedActionArray>(actionJson, _jsonOptions);
            if (array is null) continue;

            var queue = new List<PlannedAction>();
            foreach (var entry in array.Actions)
                if (RulesWireMapping.ToPlannedAction(entry) is { } action)
                    queue.Add(action);
            plans[combatantId] = queue;
        }
        return plans;
    }

    // ----- Outbound mapping -----

    /// <summary>
    /// Every condition that can turn up this round, by id, in its stored shape (with its description): the
    /// ones combatants already carry, the ones their abilities apply, and Defend's built-in Guarded. The
    /// resolver's conditions carry no description, so results are mapped back through this.
    /// </summary>
    private static Dictionary<string, ConditionValues> ConditionLookup(Dictionary<string, CombatantRecord> records)
    {
        var lookup = new Dictionary<string, ConditionValues> { [RulesConfig.GuardedId] = ConditionCatalog.Guarded };
        foreach (var r in records.Values)
        {
            foreach (var effect in r.Entity.Profile?.Abilities?.SelectMany(a => a.Effects) ?? [])
                if (effect.Condition is { } c) lookup.TryAdd(c.Id, c);
            foreach (var stored in r.StoredConditions)
                lookup.TryAdd(stored.Condition.Id, stored.Condition);
        }
        return lookup;
    }

    /// <summary>The resolver's conditions in their stored shape, for Redis and the payload.</summary>
    private static List<ActiveConditionValues> ToStored(
        IReadOnlyList<ActiveCondition> conditions, Dictionary<string, ConditionValues> lookup) =>
        conditions.Select(c => new ActiveConditionValues
        {
            Condition = (lookup.TryGetValue(c.Id, out var v) ? v : ConditionMapping.FromRules(c.Definition)).Copy(),
            RoundsLeft = c.RoundsLeft,
            SourceId = c.SourceId,
        }).ToList();

    private static List<GameEvent> BuildGameEvents(Guid encounterId, List<TickResult> tickResults)
    {
        var events = new List<GameEvent>();
        var now = DateTimeOffset.UtcNow;

        foreach (var tick in tickResults)
        {
            foreach (var movement in tick.Movements)
            {
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(),
                    EncounterId = encounterId,
                    OccurredAt = now,
                    EventType = "movement",
                    Payload = JsonSerializer.Serialize(new { movement.CombatantId, movement.FinalPosition, movement.WasBlocked }, _jsonOptions),
                });
            }
            foreach (var watch in tick.Watching ?? [])
            {
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(),
                    EncounterId = encounterId,
                    OccurredAt = now,
                    EventType = "reaction_prepared",
                    Payload = JsonSerializer.Serialize(new { watch.CombatantId, watch.AbilityId }, _jsonOptions),
                });
            }
            foreach (var reaction in tick.Reactions ?? [])
            {
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(),
                    EncounterId = encounterId,
                    OccurredAt = now,
                    EventType = reaction.Kind == "opportunity" ? "opportunity_attack" : "reaction_fired",
                    Payload = JsonSerializer.Serialize(new
                    {
                        AttackerId = reaction.ReactorId, TargetId = reaction.TriggerId, reaction.AbilityId, reaction.Attack?.Roll,
                        reaction.Attack?.Hit, reaction.Attack?.Damage, reaction.Attack?.TargetNewHp, reaction.Step,
                    }, _jsonOptions),
                });
            }
            foreach (var use in tick.AbilityUses ?? [])
            {
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(),
                    EncounterId = encounterId,
                    OccurredAt = now,
                    EventType = use.WastedReason is null or "no_targets" ? "ability_used" : "ability_refused",
                    Payload = JsonSerializer.Serialize(new { use.CombatantId, use.AbilityId, use.TargetIds, use.WastedReason }, _jsonOptions),
                });
            }
            foreach (var heal in tick.Heals ?? [])
            {
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(),
                    EncounterId = encounterId,
                    OccurredAt = now,
                    EventType = heal.WastedReason is not null ? "heal_wasted" : heal.Revived ? "heal_revived" : "heal",
                    Payload = JsonSerializer.Serialize(new { heal.HealerId, heal.TargetId, heal.AbilityId, heal.Amount, heal.TargetNewHp }, _jsonOptions),
                });
            }
            foreach (var condition in tick.Conditions ?? [])
            {
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(),
                    EncounterId = encounterId,
                    OccurredAt = now,
                    EventType = condition.Result == "wasted" ? "condition_wasted" : $"condition_{condition.Result}",
                    Payload = JsonSerializer.Serialize(new { condition.SourceId, condition.TargetId, condition.ConditionId, condition.AbilityId, condition.RoundsLeft }, _jsonOptions),
                });
            }
            foreach (var blocked in tick.Blocked ?? [])
            {
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(),
                    EncounterId = encounterId,
                    OccurredAt = now,
                    EventType = "action_blocked",
                    Payload = JsonSerializer.Serialize(new { blocked.CombatantId, blocked.ActionType, blocked.AbilityId, blocked.ConditionId }, _jsonOptions),
                });
            }
            foreach (var call in tick.CallOuts ?? [])
            {
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(),
                    EncounterId = encounterId,
                    OccurredAt = now,
                    EventType = "call_out",
                    Payload = JsonSerializer.Serialize(new
                    {
                        call.CallerId,
                        Reported = call.Reported.Select(r => new { r.CombatantId, r.Position, r.Status }),
                    }, _jsonOptions),
                });
            }
            // Hiding (3C.3, SPRINT_3C H10): "hidden" (a Hide that worked or failed), "revealed", "spotted".
            foreach (var hide in tick.Hides ?? [])
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(), EncounterId = encounterId, OccurredAt = now,
                    EventType = hide.Success ? "hidden" : "hide_failed",
                    Payload = JsonSerializer.Serialize(new { hide.CombatantId, hide.SeenById }, _jsonOptions),
                });
            foreach (var reveal in tick.Revealed ?? [])
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(), EncounterId = encounterId, OccurredAt = now, EventType = "revealed",
                    Payload = JsonSerializer.Serialize(new { reveal.CombatantId, reveal.Step }, _jsonOptions),
                });
            foreach (var spot in tick.Spotted ?? [])
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(), EncounterId = encounterId, OccurredAt = now, EventType = "spotted",
                    Payload = JsonSerializer.Serialize(new { spot.HiddenId, spot.SpotterId, spot.Roll, spot.Perception, spot.Automatic }, _jsonOptions),
                });
            foreach (var escape in tick.Escapes ?? [])
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(), EncounterId = encounterId, OccurredAt = now,
                    EventType = escape.WastedReason is null ? "escaped" : "escape_failed",
                    Payload = JsonSerializer.Serialize(new { escape.CombatantId, escape.WastedReason }, _jsonOptions),
                });
            foreach (var attack in tick.Attacks)
            {
                var eventType = attack.Wasted ? "attack_wasted" : attack.Defended is { } defended ? $"attack_{defended}"
                    : attack.Hit ? "attack_hit" : "attack_miss";
                events.Add(new GameEvent
                {
                    Id = Guid.NewGuid(),
                    EncounterId = encounterId,
                    OccurredAt = now,
                    EventType = eventType,
                    Payload = JsonSerializer.Serialize(new { attack.AttackerId, attack.TargetId, attack.Damage, attack.TargetNewHp }, _jsonOptions),
                });
            }
        }

        return events;
    }
}
