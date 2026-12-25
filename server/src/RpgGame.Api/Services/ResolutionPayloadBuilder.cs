using RpgGame.Api.Conditions;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Domain.Entities;
using RpgGame.Rules;

namespace RpgGame.Api.Services;

/// <summary>
/// Maps a resolved round (<see cref="RoundOutcome"/>) to the hub's <see cref="ResolutionPayload"/>, feed text included.
/// With no filter it's the full round: what the GM gets, and everyone when fog of war is off, byte for byte as before 3C.
/// With a <see cref="ResolutionViewFilter"/> it's one player's copy of a fogged round (3C PR 2, SPRINT_3C V7): records about
/// enemies they didn't see are dropped or made anonymous before the feed text is written, so no line holds a hidden fact.
/// </summary>
internal sealed class ResolutionPayloadBuilder(
    Dictionary<string, CombatantRecord> records,
    Dictionary<string, ConditionValues> conditionLookup,
    EncounterState start,
    RoundOutcome outcome,
    IReadOnlyList<EncounterCombatant> combatants,
    IReadOnlyDictionary<string, List<ActiveConditionValues>> finalConditions,
    int newRoundNumber,
    RulesConfig? config = null)
{
    private readonly RulesConfig _config = config ?? RulesConfig.Default;

    private string NameOf(string id) => records.TryGetValue(id, out var r) ? r.State.Name : "Unknown";

    private string AbilityNameOf(string casterId, string abilityId) =>
        (records.TryGetValue(casterId, out var r) ? r.State.Profile.FindAbility(abilityId)?.Name : null) ?? abilityId;

    /// <summary>The round's payload: the full round with no <paramref name="view"/>, else that viewer's copy.</summary>
    public ResolutionPayload Build(ResolutionViewFilter? view = null)
    {
        bool Ends(string id) => view is null || view.Knows(id, Moment.EndOfRound);

        var finalStates = outcome.Next.Combatants.ToDictionary(c => c.Id);
        var updatedCombatants = combatants
            .Where(c => Ends(c.Id.ToString()))
            .Select(c =>
            {
                var id = c.Id.ToString();
                var final = finalStates[id];
                return CombatantDtos.Planning(c, final.Hp, final.Status, final.BleedoutRoundsLeft, final.Cooldowns, finalConditions[id],
                    final.Position, outcome.Next.Map, final.Hidden, _config, final.Stamina);
            }).ToList();

        var endOfRound = outcome.EndOfRound.Where(b => Ends(b.CombatantId)).Select(b =>
        {
            var name = NameOf(b.CombatantId);
            return new BleedoutResultDto(b.CombatantId, name, b.RoundsLeft, b.Died, ResolutionFeedFormatter.Bleedout(b, name));
        }).ToList();

        // Netted per combatant: the last line of each combatant's run shows the HP, so pick the rows first.
        var periodicShown = outcome.PeriodicEffects.Where(p => Ends(p.CombatantId)).ToList();
        var periodic = periodicShown.Select((p, i) =>
        {
            var name = NameOf(p.CombatantId);
            var condition = conditionLookup.GetValueOrDefault(p.ConditionId);
            var conditionName = condition?.Name ?? p.ConditionId;
            bool last = i == periodicShown.Count - 1 || periodicShown[i + 1].CombatantId != p.CombatantId;
            return new PeriodicResultDto(p.CombatantId, name, p.ConditionId, conditionName, condition?.Harmful ?? false,
                condition?.Tags ?? [], p.Kind == PeriodicKind.Heal ? "heal" : "damage", p.Amount, p.ConditionDamage,
                p.HpAfter, RulesWireMapping.ToWire(p.Status), p.Fell,
                ResolutionFeedFormatter.Periodic(p, name, conditionName, last));
        }).ToList();

        // A prepared reaction is the watcher's side's business (V10).
        var unused = outcome.UnusedReactions.Where(u => view is null || view.IsAlly(u.CombatantId)).Select(u =>
        {
            var name = NameOf(u.CombatantId);
            var abilityName = AbilityNameOf(u.CombatantId, u.AbilityId);
            return new UnusedReactionDto(u.CombatantId, name, u.AbilityId, abilityName, ResolutionFeedFormatter.UnusedReaction(name, abilityName));
        }).ToList();

        var expired = outcome.ExpiredConditions.Where(x => Ends(x.CombatantId)).Select(x =>
        {
            var name = NameOf(x.CombatantId);
            var conditionName = conditionLookup.TryGetValue(x.ConditionId, out var c) ? c.Name : x.ConditionId;
            return new ExpiredConditionDto(x.CombatantId, name, x.ConditionId, conditionName,
                ResolutionFeedFormatter.ConditionExpired(name, conditionName));
        }).ToList();

        var recovered = _config.Stamina is null ? null : outcome.StaminaRecovered.Where(s => Ends(s.CombatantId)).Select(s =>
        {
            var name = NameOf(s.CombatantId);
            return new StaminaRecoveredDto(s.CombatantId, name, s.Amount, s.After, ResolutionFeedFormatter.StaminaRecovered(name, s.Amount));
        }).ToList();

        var defeated = outcome.DefeatedThisRound.Where(id => view is null || view.Knows(id, FallMoment(id)) || Ends(id)).ToList();
        var revived = outcome.RevivedThisRound.Where(Ends).ToList();
        var ticks = outcome.Ticks.Select(t => ToTickResult(t, view)).ToList();

        return new ResolutionPayload(ticks, newRoundNumber, defeated, updatedCombatants, ToQueues(view), endOfRound, revived,
            expired, periodic, unused, Fogged: view is not null, StaminaRecovered: recovered);
    }

    /// <summary>When a combatant that fell this round fell: the step of the reaction or the Attack phase that dropped it, else the end of round.</summary>
    private Moment FallMoment(string id)
    {
        foreach (var tick in outcome.Ticks)
        {
            if (tick.Reactions.FirstOrDefault(r => r.Step > 0 && r.Attack is { TargetDefeated: true } a && a.TargetId == id) is { } r)
                return Moment.AtStep(tick.Index, r.Step);
            if (tick.Attacks.Any(a => a.TargetDefeated && a.TargetId == id)) return Moment.Attack(tick.Index);
        }
        return Moment.EndOfRound;
    }

    private TickResult ToTickResult(TickOutcome tick, ResolutionViewFilter? view)
    {
        int t = tick.Index;
        var attackMoment = Moment.Attack(t);
        bool Knows(string? id, Moment m) => view is null || view.Knows(id, m);

        var movements = tick.Movements.Select(m => ToMovement(m, t, view)).OfType<MovementResult>().ToList();

        var attacks = tick.Attacks
            .Select(a => ToAttack(a, attackMoment, view,
                a.AbilityId is null ? null : AbilityNameOf(a.AttackerId, a.AbilityId),
                abilityName => ResolutionFeedFormatter.Attack(a, NameOf(a.AttackerId), NameOf(a.TargetId), abilityName)))
            .OfType<AttackResult>().ToList();

        var reactions = tick.Reactions.Select(x => ToReaction(x, t, view)).OfType<ReactionResult>().ToList();

        var effects = tick.Effects
            .Where(e => Knows(e.CombatantId, attackMoment) && (e.TargetId is null || Knows(e.TargetId, attackMoment)))
            .Select(e => new EffectResult(
                e.CombatantId,
                RulesWireMapping.ToWire(e.Type),
                ResolutionFeedFormatter.Effect(e, NameOf(e.CombatantId), e.TargetId is null ? "" : NameOf(e.TargetId)),
                e.TargetId,
                RulesWireMapping.ToWire(e.WastedReason))).ToList();

        var abilityUses = tick.AbilityUses.Where(u => Knows(u.CombatantId, attackMoment)).Select(u =>
        {
            var name = NameOf(u.CombatantId);
            var abilityName = AbilityNameOf(u.CombatantId, u.AbilityId);
            var known = u.TargetIds.Where(id => Knows(id, attackMoment)).ToList();
            var targetNames = view is null
                ? u.TargetIds.Select(NameOf).ToList()
                : u.TargetIds.Select(id => Knows(id, attackMoment) ? NameOf(id) : ResolutionFeedFormatter.UnseenEnemy).Distinct().ToList();
            return new AbilityUseResult(
                u.CombatantId, name, u.AbilityId, abilityName, known,
                RulesWireMapping.ToWire(u.WastedReason),
                ResolutionFeedFormatter.AbilityUse(u, name, abilityName, targetNames),
                u.StaminaRestored);
        }).ToList();

        var heals = tick.Heals.Select(h => ToHeal(h, attackMoment, view)).OfType<HealResult>().ToList();

        var conditions = tick.Conditions.Select(c => ToCondition(c, t, view)).OfType<ConditionResult>().ToList();

        var blocked = tick.Blocked.Where(b => Knows(b.CombatantId, Moment.TickStart(t))).Select(b =>
        {
            var name = NameOf(b.CombatantId);
            var conditionName = conditionLookup.TryGetValue(b.ConditionId, out var c) ? c.Name
                : b.ConditionId switch { StaminaMath.WindedId => "Winded", StaminaMath.StaggeredId => "Staggered", var id => id };
            return new BlockedActionResult(b.CombatantId, name, RulesWireMapping.ToWire(b.Action.Type), b.Action.AbilityId,
                b.ConditionId, conditionName, b.Block == BlockKind.All ? "all" : "move",
                b.ConditionId is StaminaMath.WindedId or StaminaMath.StaggeredId
                    ? ResolutionFeedFormatter.TooTired(b.ConditionId, name)
                    : ResolutionFeedFormatter.Blocked(b.Block, name, conditionName));
        }).ToList();

        // A prepared reaction is the watcher's side's business until it fires (V10).
        var watching = tick.Watching.Where(w => view is null || view.IsAlly(w.CombatantId)).Select(w =>
        {
            var name = NameOf(w.CombatantId);
            var abilityName = AbilityNameOf(w.CombatantId, w.AbilityId);
            return new WatchingResult(w.CombatantId, name, w.AbilityId, abilityName, ResolutionFeedFormatter.Watching(name, abilityName));
        }).ToList();

        return new TickResult(t, movements, attacks, effects, abilityUses, heals, conditions, blocked, reactions, watching,
            view is null ? null : Sightings(tick, view), CallOuts(tick, view), Hides(tick, view), Revealed(tick, view),
            Spotted(tick, view), Stamina(tick, view), Escapes(tick, view));
    }

    /// <summary>Stamina after the tick (stamina rules; null without them), for the combatants the viewer sees then.</summary>
    private List<StaminaChangeDto>? Stamina(TickOutcome tick, ResolutionViewFilter? view) => _config.Stamina is null ? null
        : tick.Stamina.Where(s => view is null || view.Knows(s.CombatantId, Moment.Attack(tick.Index))).Select(s =>
        {
            var name = NameOf(s.CombatantId);
            return new StaminaChangeDto(s.CombatantId, name, s.Before, s.After, s.Winded, s.Staggered,
                ResolutionFeedFormatter.StaminaChange(s, name));
        }).ToList();

    /// <summary>
    /// Hide attempts (3C PR 4), null when there were none: shown to a viewer who saw the hider then; the enemy who stopped it
    /// is named only if the viewer knows it.
    /// </summary>
    private List<HideResult>? Hides(TickOutcome tick, ResolutionViewFilter? view)
    {
        var moment = Moment.Attack(tick.Index);
        var list = tick.Hides
            .Where(h => view is null || view.Knows(h.CombatantId, moment))
            .Select(h =>
            {
                var name = NameOf(h.CombatantId);
                var seenBy = h.SeenById is { } id && (view is null || view.Knows(id, moment)) ? id : null;
                var seenByName = seenBy is null ? null : NameOf(seenBy);
                return new HideResult(h.CombatantId, name, h.Success, seenBy, seenByName,
                    h.Success ? ResolutionFeedFormatter.Hides(name) : ResolutionFeedFormatter.CantHide(name, seenByName));
            }).ToList();
        return list.Count == 0 ? null : list;
    }

    /// <summary>Reveals (3C PR 4), null when there were none: shown to a viewer who sees the combatant once it gave itself away.</summary>
    private List<RevealedResult>? Revealed(TickOutcome tick, ResolutionViewFilter? view)
    {
        var list = tick.Revealed
            .Where(r => view is null || view.Knows(r.CombatantId, r.Step > 0 ? Moment.AtStep(tick.Index, r.Step) : Moment.Attack(tick.Index)))
            .Select(r =>
            {
                var name = NameOf(r.CombatantId);
                return new RevealedResult(r.CombatantId, name, r.Step, ResolutionFeedFormatter.SpringsFromHiding(name));
            }).ToList();
        return list.Count == 0 ? null : list;
    }

    /// <summary>
    /// Spots (3C PR 4), null when there were none. The spotter's side learns who it spotted (it's visible to them from now
    /// on); the Hidden one's side learns it's been spotted, by whom only if it sees the spotter.
    /// </summary>
    private List<SpottedResult>? Spotted(TickOutcome tick, ResolutionViewFilter? view)
    {
        var moment = Moment.Attack(tick.Index);
        var list = new List<SpottedResult>();
        foreach (var s in tick.Spotted)
        {
            bool knowsSpotter = view is null || view.Knows(s.SpotterId, moment);
            if (!knowsSpotter && !view!.Knows(s.HiddenId, moment)) continue;
            var hiddenName = NameOf(s.HiddenId);
            var spotterName = knowsSpotter ? NameOf(s.SpotterId) : null;
            list.Add(new SpottedResult(s.HiddenId, hiddenName, knowsSpotter ? s.SpotterId : null, spotterName,
                s.D20, s.Perception, s.Automatic, ResolutionFeedFormatter.Spotted(s, spotterName, hiddenName)));
        }
        return list.Count == 0 ? null : list;
    }

    /// <summary>
    /// The tick's Call Outs (3C.2, SPRINT_3C S2), null when there were none (so rounds without any look as before). A
    /// viewer hears an ally's whole report; an enemy's only as a warning, and only if they saw the caller then.
    /// </summary>
    private List<CallOutResult>? CallOuts(TickOutcome tick, ResolutionViewFilter? view)
    {
        var moment = Moment.Attack(tick.Index);
        var calls = new List<CallOutResult>();
        foreach (var c in tick.CallOuts)
        {
            var callerName = NameOf(c.CallerId);
            if (view is not null && !view.IsAlly(c.CallerId))
            {
                if (view.Knows(c.CallerId, moment))
                    calls.Add(new CallOutResult(c.CallerId, callerName, [], ResolutionFeedFormatter.ShoutsAWarning(callerName)));
                continue;
            }
            var reported = c.Reported
                .Select(r => new ReportedEnemyDto(r.CombatantId, NameOf(r.CombatantId), Dto(r.Position), RulesWireMapping.ToWire(r.Status)))
                .ToList();
            calls.Add(new CallOutResult(c.CallerId, callerName, reported,
                ResolutionFeedFormatter.CallOut(callerName, c.Reported.Select(r => (NameOf(r.CombatantId), r.Position, r.Status)))));
        }
        return calls.Count == 0 ? null : calls;
    }

    /// <summary>Escapes (SPRINT_H2_2 E8), null when there were none: an enemy's only for a viewer who saw it go.</summary>
    private List<EscapeResultDto>? Escapes(TickOutcome tick, ResolutionViewFilter? view)
    {
        var list = tick.Escapes
            .Where(e => view is null || view.Knows(e.CombatantId, Moment.Attack(tick.Index)))
            .Select(e => new EscapeResultDto(e.CombatantId, NameOf(e.CombatantId), RulesWireMapping.ToWire(e.WastedReason),
                ResolutionFeedFormatter.Escape(e, NameOf(e.CombatantId))))
            .ToList();
        return list.Count == 0 ? null : list;
    }

    private static PositionDto Dto(GridPosition p) => new(p.X, p.Y);

    /// <summary>
    /// A move. An ally's is whole; an enemy's keeps the steps at which the viewer saw it (V7): each seen path cell with its
    /// step, then its last cell at every later step it was seen standing there. Never seen → dropped. Who blocked it is
    /// named only if the viewer saw them.
    /// </summary>
    private MovementResult? ToMovement(MovementOutcome m, int tick, ResolutionViewFilter? view)
    {
        var path = m.Path.Select(Dto).ToList();
        var blockedBy = view is null || view.Knows(m.BlockedById, Moment.Attack(tick)) ? m.BlockedById : null;
        var full = new MovementResult(m.CombatantId, NameOf(m.CombatantId), path, Dto(m.FinalPosition), m.WasBlocked, blockedBy,
            m.AbilityId, RulesWireMapping.ToWire(m.StopReason), m.Disengaging);
        if (view is null || view.IsAlly(m.CombatantId)) return full;

        int last = m.Path.Count - 1, steps = view.Sightings.StepsIn(tick);
        var cells = new List<PositionDto>();
        var seenSteps = new List<int>();
        for (int s = 0; s <= Math.Max(last, steps); s++)
        {
            if (!view.Knows(m.CombatantId, Moment.AtStep(tick, s))) continue;
            cells.Add(path[Math.Min(s, last)]);
            seenSteps.Add(s);
        }
        var final = view.Knows(m.CombatantId, Moment.Attack(tick)) ? full.FinalPosition : null;
        if (cells.Count == 0) return null;
        return full with { Path = cells, PathSteps = seenSteps, FinalPosition = final };
    }

    /// <summary>
    /// Stationary enemies the viewer saw at some moment of the tick (enemies that moved are in its movements), with the
    /// steps they were seen at: how a player's character walking into view of a still enemy shows it mid-round.
    /// </summary>
    private List<SightingDto> Sightings(TickOutcome tick, ResolutionViewFilter view)
    {
        int t = tick.Index, steps = view.Sightings.StepsIn(t);
        var movers = tick.Movements.Select(m => m.CombatantId).ToHashSet();
        var sightings = new List<SightingDto>();
        foreach (var c in start.Combatants)
        {
            if (view.IsAlly(c.Id) || movers.Contains(c.Id) || view.Sightings.PositionAt(c.Id, Moment.TickStart(t)) is not { } at) continue;
            var seen = Enumerable.Range(0, steps + 1).Where(s => view.Knows(c.Id, Moment.AtStep(t, s))).ToList();
            bool after = view.Knows(c.Id, Moment.Attack(t));
            if (seen.Count > 0 || after) sightings.Add(new SightingDto(c.Id, NameOf(c.Id), Dto(at), seen, after));
        }
        return sightings;
    }

    private static AttackRollDto? RollDto(AttackRoll? r) => r is null ? null
        : new AttackRollDto(r.D20, r.Accuracy, r.TargetDodge, r.ConditionAccuracy, r.ConditionDodge, r.ReactionDodge,
            r.ChannelingAccuracy, r.ChannelingDodge, r.HeightAccuracy, r.AmbushAccuracy,
            r.TraitAccuracy, r.TraitDodge, r.TraitAccuracyName, r.TraitDodgeName);

    private AttackResult FullAttack(AttackOutcome a, string feedText) => new(
        a.AttackerId, NameOf(a.AttackerId),
        a.TargetId, NameOf(a.TargetId),
        RulesWireMapping.ToWire(a.AttackType), a.Hit, a.Damage,
        a.TargetHpAfter, a.TargetDefeated, a.Wasted,
        feedText,
        RollDto(a.Roll),
        RulesWireMapping.ToWire(a.WastedReason),
        RulesWireMapping.ToWire(a.TargetStatus),
        a.FinishingBlow,
        a.AbilityId,
        a.MoveBonus,
        a.ConditionDamage,
        a.InterceptedFromId,
        a.ChannelingDamage,
        a.TraitDamage,
        a.TraitDamageName,
        a.AmbushDamage,
        RulesWireMapping.ToWire(a.Defended),
        a.StaminaDamage,
        a.WindedDamage,
        a.DamageAbsorbed);

    /// <summary>
    /// An attack, as the viewer saw it at <paramref name="moment"/> (V7): both sides seen → whole; neither → dropped; an
    /// unseen attacker → "an unseen enemy" (a wasted one is dropped: nothing reached the target); an unseen target → hit or
    /// miss only.
    /// </summary>
    /// <param name="fullFeed">The line when both sides are seen, given the ability's name.</param>
    /// <param name="intoFogWho">Who attacked, for a line into the fog; defaults to <see cref="ResolutionFeedFormatter.AttackerPhrase"/>.</param>
    private AttackResult? ToAttack(
        AttackOutcome a, Moment moment, ResolutionViewFilter? view, string? abilityName, Func<string?, string> fullFeed,
        string? intoFogWho = null)
    {
        if (view is null) return FullAttack(a, fullFeed(abilityName));
        bool attackerSeen = view.Knows(a.AttackerId, moment), targetSeen = view.Knows(a.TargetId, moment);
        var interceptedFrom = view.Knows(a.InterceptedFromId, moment) ? a.InterceptedFromId : null;
        if (attackerSeen && targetSeen) return FullAttack(a, fullFeed(abilityName)) with { InterceptedFromId = interceptedFrom };
        if (!attackerSeen && !targetSeen) return null;
        if (!attackerSeen)
        {
            if (a.Wasted) return null;
            return FullAttack(a, ResolutionFeedFormatter.UnseenAttack(a, NameOf(a.TargetId))) with
            {
                AttackerId = null, AttackerName = null, AbilityId = null, MoveBonus = 0, ConditionDamage = 0, ChannelingDamage = 0,
                TraitDamage = 0, TraitDamageName = null, AmbushDamage = 0,
                InterceptedFromId = interceptedFrom,
                Roll = a.Roll is { } hidden
                    ? new AttackRollDto(hidden.D20, hidden.Accuracy, hidden.TargetDodge, ConditionDodge: hidden.ConditionDodge,
                        ReactionDodge: hidden.ReactionDodge, ChannelingDodge: hidden.ChannelingDodge,
                        TraitDodge: hidden.TraitDodge, TraitDodgeName: hidden.TraitDodgeName)
                    : null,
            };
        }
        var who = intoFogWho ?? ResolutionFeedFormatter.AttackerPhrase(a, NameOf(a.AttackerId), abilityName);
        return FullAttack(a, ResolutionFeedFormatter.AttackIntoFog(a, who)) with
        {
            TargetId = null, TargetName = null, Damage = 0, TargetNewHp = 0, TargetDefeated = false,
            TargetStatus = RulesWireMapping.ToWire(CombatantStatus.Standing), FinishingBlow = false,
            MoveBonus = 0, ConditionDamage = 0, ChannelingDamage = 0, InterceptedFromId = interceptedFrom,
            TraitDamage = 0, TraitDamageName = null, AmbushDamage = 0,
            Defended = null, StaminaDamage = 0, WindedDamage = 0, DamageAbsorbed = 0,
            Roll = a.Roll is { } own
                ? new AttackRollDto(own.D20, own.Accuracy, 0, ConditionAccuracy: own.ConditionAccuracy,
                    ChannelingAccuracy: own.ChannelingAccuracy, HeightAccuracy: own.HeightAccuracy,
                    TraitAccuracy: own.TraitAccuracy, TraitAccuracyName: own.TraitAccuracyName)
                : null,
        };
    }

    /// <summary>
    /// A reaction, at the step it fired on (or the Attack phase for attack triggers), V7 / V10: its attack follows the
    /// attack rule; Parry, Intercept and a reaction with no attack need the reactor seen.
    /// </summary>
    private ReactionResult? ToReaction(ReactionOutcome x, int tick, ResolutionViewFilter? view)
    {
        var moment = x.Step > 0 ? Moment.AtStep(tick, x.Step) : Moment.Attack(tick);
        var reactorName = NameOf(x.ReactorId);
        var triggerName = NameOf(x.TriggerId);
        var abilityName = x.AbilityId is null ? null : AbilityNameOf(x.ReactorId, x.AbilityId);
        string FullFeed(string? _) => ResolutionFeedFormatter.Reaction(x, reactorName, triggerName, abilityName,
            x.InterceptedFromId is null ? null : NameOf(x.InterceptedFromId));
        var full = new ReactionResult(x.ReactorId, reactorName, x.TriggerId, triggerName, RulesWireMapping.ToWire(x.Kind),
            x.AbilityId, abilityName, x.Step, null, FullFeed(null));

        if (x.Attack is not { } attack)
        {
            if (view is null) return full;
            if (!view.Knows(x.ReactorId, moment)) return null;
            bool triggerSeen = view.Knows(x.TriggerId, moment);
            if (triggerSeen && (x.InterceptedFromId is null || view.Knows(x.InterceptedFromId, moment))) return full;
            var feed = ResolutionFeedFormatter.Reaction(x, reactorName,
                triggerSeen ? triggerName : ResolutionFeedFormatter.UnseenEnemy, abilityName,
                x.InterceptedFromId is null ? null
                : view.Knows(x.InterceptedFromId, moment) ? NameOf(x.InterceptedFromId) : ResolutionFeedFormatter.UnseenEnemy);
            return full with { TriggerId = triggerSeen ? x.TriggerId : null, TriggerName = triggerSeen ? triggerName : null, FeedText = feed };
        }

        var intoFogWho = $"{reactorName}'s {abilityName ?? "opportunity attack"}";
        if (ToAttack(attack, moment, view, abilityName, FullFeed, intoFogWho) is not { } shown) return null;
        var result = full with { Attack = shown, FeedText = shown.FeedText };
        if (shown.AttackerId is null) result = result with { ReactorId = null, ReactorName = null, AbilityId = null, AbilityName = null };
        if (shown.TargetId is null) result = result with { TriggerId = null, TriggerName = null };
        return result;
    }

    private HealResult? ToHeal(HealOutcome h, Moment moment, ResolutionViewFilter? view)
    {
        var healerName = NameOf(h.HealerId);
        var targetName = NameOf(h.TargetId);
        var abilityName = AbilityNameOf(h.HealerId, h.AbilityId);
        var full = new HealResult(
            h.HealerId, healerName, h.TargetId, targetName, h.AbilityId, h.Amount, h.TargetHpAfter, h.Revived,
            RulesWireMapping.ToWire(h.TargetStatus), RulesWireMapping.ToWire(h.WastedReason),
            ResolutionFeedFormatter.Heal(h, healerName, targetName, abilityName),
            h.ChannelingHealing);
        if (view is null) return full;
        bool healerSeen = view.Knows(h.HealerId, moment), targetSeen = view.Knows(h.TargetId, moment);
        if (healerSeen && targetSeen) return full;
        if (!healerSeen && !targetSeen) return null;
        if (!healerSeen)
            return h.Wasted ? null : full with
            {
                HealerId = null, HealerName = null, AbilityId = "", ChannelingHealing = 0,
                FeedText = ResolutionFeedFormatter.UnseenHeal(h, targetName),
            };
        return full with
        {
            TargetId = null, TargetName = null, Amount = 0, TargetNewHp = 0, Revived = false,
            TargetStatus = RulesWireMapping.ToWire(CombatantStatus.Standing), ChannelingHealing = 0,
            FeedText = ResolutionFeedFormatter.HealIntoFog(h, healerName, abilityName),
        };
    }

    /// <summary>
    /// A condition: Guarded at the start of the tick, an ability's in its Effects phase (the Attack-phase moment). Needs the
    /// target seen; an unseen source leaves only what happened to the target (a failed one is dropped).
    /// </summary>
    private ConditionResult? ToCondition(ConditionOutcome c, int tick, ResolutionViewFilter? view)
    {
        var moment = c.AbilityId is null ? Moment.TickStart(tick) : Moment.Attack(tick);
        var sourceName = NameOf(c.SourceId);
        var targetName = NameOf(c.TargetId);
        var definition = conditionLookup.GetValueOrDefault(c.ConditionId);
        var conditionName = definition?.Name ?? c.ConditionId;
        var abilityName = c.AbilityId is null ? null : AbilityNameOf(c.SourceId, c.AbilityId);
        var full = new ConditionResult(
            c.SourceId, sourceName, c.TargetId, targetName, c.ConditionId, conditionName, definition?.Harmful ?? false,
            c.AbilityId, RulesWireMapping.ToWire(c.Result), c.RoundsLeft, RulesWireMapping.ToWire(c.WastedReason),
            ResolutionFeedFormatter.Condition(c, sourceName, targetName, conditionName, abilityName));
        if (view is null) return full;
        if (!view.Knows(c.TargetId, moment)) return null;
        if (view.Knows(c.SourceId, moment)) return full;
        if (c.Wasted) return null;
        return full with
        {
            SourceId = null, SourceName = null,
            FeedText = ResolutionFeedFormatter.Condition(c, "", targetName, conditionName, abilityName: null),
        };
    }

    /// <summary>
    /// The resolved queues, in plan order, with each action's AP cost (so clients can show what ran in which tick). A
    /// viewer gets their side's whole; an enemy's only for the ticks they saw it in, each tagged with its tick and without
    /// the cell it was heading for (V7). Targets they never saw that tick are left out.
    /// </summary>
    private List<CombatantQueueDto> ToQueues(ResolutionViewFilter? view)
    {
        var queues = new List<CombatantQueueDto>();
        foreach (var (id, plan) in outcome.ResolvedPlans)
        {
            if (!records.TryGetValue(id, out var record)) continue;
            var state = record.State;
            bool ally = view is null || view.IsAlly(id);
            var actions = new List<QueuedActionDto>();
            for (int i = 0; i < plan.Count; i++)
            {
                var a = plan[i];
                if (!ally && !view!.KnowsInTick(id, i)) continue;
                bool Shown(string target) => view is null || view.KnowsInTick(target, i);
                actions.Add(new QueuedActionDto(
                    RulesWireMapping.ToWire(a.Type),
                    _config.ApCost(a, state.Profile),
                    a.TargetCombatantId is { } target && Shown(target) ? target : null,
                    ally && a.TargetCell is { } c ? new PositionDto(c.X, c.Y) : null,
                    a.AbilityId,
                    a.TargetCombatantIds is { } targets ? (view is null ? targets : targets.Where(Shown).ToList()) : null,
                    ally ? null : i));
            }
            if (!ally && actions.Count == 0) continue;
            queues.Add(new CombatantQueueDto(
                id,
                state.Name,
                ConditionMath.EffectiveMaxAp(state.Profile, Channeling.WithBudget(state, start.Map)),
                actions));
        }
        return queues;
    }
}
