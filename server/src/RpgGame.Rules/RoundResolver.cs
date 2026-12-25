namespace RpgGame.Rules;

/// <summary>
/// Resolves one round of simultaneously planned actions using the tick model
/// (docs/design/TICK_RESOLUTION.md): one tick per queue position, and within each tick
/// Movement → Attacks → Effects (DESIGN_SPIKE Decision 1).
/// </summary>
/// <remarks>
/// <para>Pure: never mutates its inputs and does no I/O, logging or clock access. All randomness
/// comes from the supplied <see cref="IDiceRoller"/>.</para>
/// <para><b>Plan order matters.</b> <c>plans</c> is enumerated in its given order, which decides
/// the order dice are rolled, the order of results within a tick, and who is reported as the
/// blocker when tied-speed movers contest a cell. Pass an insertion-ordered dictionary such as <see cref="Dictionary{TKey,TValue}"/>.</para>
/// <para>Comments tagged "Quirk N" mark current behavior that is preserved deliberately but may
/// not match the design docs; see the refactor/extract-rules-engine PR for the list. Quirk 2 (movers swap or pass
/// through each other) now holds for allies only (SPRINT_3M B1); quirk 9 (bodies block) holds until 3M PR 5.</para>
/// </remarks>
public static class RoundResolver
{
    public static RoundOutcome Resolve(
        EncounterState state,
        IReadOnlyDictionary<string, IReadOnlyList<PlannedAction>> plans,
        IDiceRoller dice,
        RulesConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(plans);
        ArgumentNullException.ThrowIfNull(dice);
        config ??= RulesConfig.Default;

        var round = new RoundContext(state, plans, dice, config);

        // Ticks = longest (affordable) queue. Always at least one tick, so a round with no plans
        // still produces one (empty) tick.
        int tickCount = Math.Max(1, round.Plans.Count == 0 ? 0 : round.Plans.Values.Max(q => q.Count));

        var ticks = new List<TickOutcome>(tickCount);
        for (int tick = 0; tick < tickCount; tick++)
        {
            // Combatants defeated in an earlier tick are skipped (CanAct), which voids
            // their remaining queued actions.
            // A combatant a condition stops from acting (Stunned) loses this tick's action (C8).
            var staminaBefore = new Dictionary<string, int>(round.Stamina);
            ResolveBlocks(round, tick);
            ResolveAbilityActivations(round, tick);
            ResolveStaminaRestores(round);
            ResolveGuards(round, tick);
            var movements = ResolveMovementPhase(round, tick);
            var (attacks, heals) = ResolveAttackPhase(round, tick);
            var effects = ResolveEffectsPhase(round, tick);
            var escapes = ResolveEscapes(round, tick);
            ResolveSpotting(round);
            ticks.Add(new TickOutcome(tick, movements, attacks, effects)
            {
                AbilityUses = round.TickUses.ToList(),
                Heals = heals,
                Conditions = round.TickConditions.ToList(),
                Blocked = round.TickBlocked.ToList(),
                Reactions = round.TickReactions.ToList(),
                Watching = round.TickWatching.ToList(),
                CallOuts = round.TickCallOuts.ToList(),
                Escapes = escapes,
                Hides = round.TickHides.ToList(),
                Revealed = round.TickRevealed.ToList(),
                SpotChecks = round.TickSpotChecks.ToList(),
                Stamina = StaminaChanges(round, staminaBefore),
            });
        }

        // Prepared reactions still watching never fired (SPRINT_3B6 X10): reported, no refund.
        var unused = state.Combatants
            .Where(c => round.Watching.ContainsKey(c.Id))
            .Select(c => new PreparedReaction(c.Id, round.Watching[c.Id].Id))
            .ToList();

        // End of round (SPRINT_3B4 C11): periodic effects (and anyone they drop) → bleedout → cooldowns →
        // conditions count down and expire.
        var periodic = ResolvePeriodic(round);
        var endOfRound = ResolveBleedout(round);
        var cooldowns = ResolveCooldowns(round);
        var (conditions, expired) = ResolveConditionCountdown(round);
        var recovered = ResolveStaminaRecovery(round);

        var next = state with
        {
            Combatants = state.Combatants.Select(c => c with
            {
                Hp = round.Hp[c.Id],
                Position = round.Positions.TryGetValue(c.Id, out var p) ? p : null, // off the map, or escaped
                Status = round.Status[c.Id],
                BleedoutRoundsLeft = round.Status[c.Id] == CombatantStatus.Downed ? round.Bleedout[c.Id] : 0,
                Cooldowns = cooldowns[c.Id],
                Conditions = conditions[c.Id],
                Hidden = round.Hidden.Contains(c.Id),
                Stamina = round.Stamina.TryGetValue(c.Id, out var stamina) ? stamina : c.Stamina,
                SteadyRounds = Math.Max(0, round.SteadyRounds.GetValueOrDefault(c.Id, c.SteadyRounds) - 1),
            }).ToList(),
        };

        // Net change over the round: someone who went down and was healed back up is in neither list.
        var defeated = round.DefeatedThisRound.Distinct().Where(round.IsOut).ToList();
        var revived = state.Combatants.Where(c => c.IsDefeated && !round.IsOut(c.Id)).Select(c => c.Id).ToList();
        return new RoundOutcome(next, ticks, defeated, round.Plans, endOfRound)
        {
            RevivedThisRound = revived,
            ExpiredConditions = expired,
            PeriodicEffects = periodic,
            UnusedReactions = unused,
            StaminaRecovered = recovered,
        };
    }

    // ----- Blocked actions (start of each tick) -----

    /// <summary>
    /// SPRINT_3B4 C8: a combatant whose conditions block every action (Stunned), from the start of the round or
    /// from an earlier tick, doesn't act this tick. Its queued action is reported once, in
    /// <see cref="TickOutcome.Blocked"/>, and doesn't resolve: a blocked ability isn't used, so no cooldown.
    /// Conditions applied in this tick's Effects phase count from the next tick.
    /// </summary>
    private static void ResolveBlocks(RoundContext round, int tick)
    {
        round.TickStunned.Clear();
        round.TickBlocked.Clear();
        // A watcher a condition now stops from acting (Stunned in an earlier tick's Effects phase) stops watching
        // from this tick on (SPRINT_3B6 X8).
        foreach (var watcherId in round.Watching.Keys.ToList())
            if (ConditionMath.IsBlocked(round.Conditions[watcherId], BlockKind.All))
                round.Watching.Remove(watcherId);
        foreach (var (combatantId, queue) in round.Plans)
        {
            if (!round.CanAct(combatantId) || ActionAt(queue, tick) is not { } action) continue;
            var stopped = ConditionMath.BlockingCondition(round.Conditions[combatantId], BlockKind.All)?.Id
                // Stamina rules (SPRINT_STAMINA_PROTOTYPE T5): a Staggered combatant loses its next action; a Winded one can't attack.
                ?? (round.Staggered.Contains(combatantId) ? StaminaMath.StaggeredId
                    : round.IsWinded(combatantId) && StaminaMath.IsAttack(action, round.Combatants[combatantId].Profile) ? StaminaMath.WindedId
                    : null);
            if (stopped is null) continue;
            round.Staggered.Remove(combatantId);
            round.TickStunned.Add(combatantId);
            round.TickBlocked.Add(new BlockedAction(combatantId, action, stopped));
        }
    }

    // ----- Ability activations (start of each tick) -----

    /// <summary>
    /// Decides which abilities queued at this tick go ahead (3B.3). An ability is used once its tick
    /// is reached by a caster who is still standing, whatever then happens to its targets, and that
    /// starts its cooldown (ABILITIES.md A10). One that isn't in the loadout or is on cooldown is
    /// refused (planning rejects both; this only guards the engine). The ones that go ahead are
    /// recorded in <see cref="RoundContext.TickAbilities"/> for this tick's phases, and every
    /// activation in <see cref="RoundContext.TickUses"/>.
    /// </summary>
    private static void ResolveAbilityActivations(RoundContext round, int tick)
    {
        round.TickAbilities.Clear();
        round.TickUses.Clear();
        round.TickConditions.Clear();
        round.TickTargets.Clear();
        round.TickHits.Clear();
        round.TickWatching.Clear();
        round.TickChanneled.Clear();
        round.TickHides.Clear();
        round.TickRevealed.Clear();
        round.TickSpotChecks.Clear();
        var uses = round.TickUses;
        foreach (var (casterId, queue) in round.Plans)
        {
            if (!round.Acts(casterId)) continue;
            var action = ActionAt(queue, tick);
            if (action?.Type != ActionType.Ability) continue;

            var caster = round.Combatants[casterId];
            var ability = caster.Profile.FindAbility(action.AbilityId);
            var targets = TargetIdsOf(action);
            var abilityId = action.AbilityId ?? "";

            bool prepared = ability is { IsPrepared: true, Trigger: not null };
            if (ability is null || (ability.Activation != AbilityActivation.Active && !prepared))
            {
                uses.Add(new AbilityUse(casterId, abilityId, targets, WastedReason.NotInLoadout));
                continue;
            }

            var used = round.UsedAbilities.TryGetValue(casterId, out var set) ? set : round.UsedAbilities[casterId] = [];
            bool usedEarlierThisRound = ability.Cooldown > 0 && used.Contains(ability.Id);
            if (caster.CooldownLeft(ability.Id) > 0 || usedEarlierThisRound)
            {
                uses.Add(new AbilityUse(casterId, abilityId, targets, WastedReason.OnCooldown));
                continue;
            }

            used.Add(ability.Id);
            // Channeling cuts the cooldown of an ability whose tick is reached on a ley cell (SPRINT_3M M16, M17 (b)),
            // prepared reactions included: where the caster stands now, at the power for this ability.
            int cut = ability.Cooldown > 0
                ? Channeling.CooldownReduction(caster.Profile.Affinities, round.ActionPower(casterId, ability))
                : 0;
            if (cut > 0) round.CooldownCuts[(casterId, ability.Id)] = cut;
            if (prepared)
            {
                // A prepared reaction (SPRINT_3B6 X8): it starts watching now, before this tick's movement, and its
                // cooldown starts whether or not it fires. Its effects resolve only when its trigger is met.
                round.Watching[casterId] = ability;
                round.TickWatching.Add(new PreparedReaction(casterId, ability.Id) { CooldownReduction = cut });
                continue;
            }
            round.TickAbilities[casterId] = new ActiveAbility(ability, action, uses.Count);
            uses.Add(new AbilityUse(casterId, abilityId, targets, StartedCooldown: ability.Cooldown > 0) { CooldownReduction = cut });
        }
    }

    /// <summary>The chosen targets of an action: the single target, or the list.</summary>
    private static IReadOnlyList<string> TargetIdsOf(PlannedAction action) =>
        action.TargetCombatantIds is { Count: > 0 } list ? list
        : string.IsNullOrEmpty(action.TargetCombatantId) ? []
        : [action.TargetCombatantId];

    /// <summary>
    /// Who an ability affects this tick, in the order its rolls are made: the chosen targets in plan
    /// order, the caster for <see cref="TargetKind.Self"/>, or for <see cref="TargetKind.Auto"/> the
    /// ones found now (after this tick's movement). An auto ability that finds nobody is marked
    /// <see cref="WastedReason.NoTargets"/> on its use; its cooldown still starts.
    /// </summary>
    private static IReadOnlyList<string> ResolveTargets(RoundContext round, string casterId, ActiveAbility active)
    {
        switch (active.Ability.Targeting.Kind)
        {
            case TargetKind.Self:
                return [casterId];
            case TargetKind.Auto:
                var found = FindAutoTargets(round, casterId, active.Ability.Targeting, IsMelee(active.Ability));
                round.TickUses[active.UseIndex] = round.TickUses[active.UseIndex] with
                {
                    TargetIds = found,
                    WastedReason = found.Count == 0 ? WastedReason.NoTargets : WastedReason.None,
                };
                return found;
            default:
                return TargetIdsOf(active.Action);
        }
    }

    /// <summary>
    /// Targets of an <see cref="TargetKind.Auto"/> ability (ABILITIES.md A4): everyone who passes the
    /// filter and is within range of the caster right now and in its line of sight, nearest first, ties in the state's combatant
    /// order (the Api loads combatants in creation order, so this repeats from run to run), at
    /// most <see cref="Targeting.Count"/>. Only standing combatants count, except for a
    /// <see cref="TargetFilter.DownedAlly"/> filter, which looks for Downed ones; nobody is finished
    /// off or revived by accident.
    /// </summary>
    private static List<string> FindAutoTargets(RoundContext round, string casterId, Targeting targeting, bool melee)
    {
        if (!round.Positions.TryGetValue(casterId, out var from)) return [];
        var caster = round.Combatants[casterId];
        var wanted = targeting.Filter == TargetFilter.DownedAlly ? CombatantStatus.Downed : CombatantStatus.Standing;
        var found = round.State.Combatants
            .Where(c => round.Status[c.Id] == wanted
                        && Relations.Matches(caster, c, targeting)
                        && (melee // a melee ability (Cleave) needs melee reach: not across a cliff (SPRINT_3M M21 #7)
                            ? round.InMeleeReach(casterId, c.Id, targeting.Range)
                            : round.WithinRange(casterId, c.Id, targeting.Range))
                        && round.CanSee(casterId, c.Id) // Cleave finds only targets it can see (SPRINT_3M M14)
                        && !round.HiddenFrom(casterId, c.Id)) // nor Hidden enemies (SPRINT_3C H5)
            .OrderBy(c => from.ChebyshevDistanceTo(round.Positions[c.Id])) // stable: ties keep the state's order
            .Select(c => c.Id);
        return (targeting.Count is { } n ? found.Take(n) : found).ToList();
    }

    /// <summary>An ability that attacks in melee: its targets are checked with melee reach (SPRINT_3M M21 #7), not range.</summary>
    private static bool IsMelee(AbilityDefinition ability) =>
        ability.Effects.OfType<AttackEffect>().Any(e => e.Roll == AttackKind.Melee);

    // ----- Defend (start of each tick) -----

    /// <summary>
    /// Defend grants Guarded at the start of its own tick, before Movement (SPRINT_3B4 C7), so it counts
    /// against this tick's attacks and every later one this round. It lasts until the end of the round;
    /// defending again refreshes it.
    /// </summary>
    private static void ResolveGuards(RoundContext round, int tick)
    {
        foreach (var (combatantId, queue) in round.Plans)
        {
            if (round.Config.Stamina is not null // no Defend in the stamina mode (SPRINT_STAMINA_PROTOTYPE T8)
                || !round.Acts(combatantId) || ActionAt(queue, tick)?.Type != ActionType.Defend) continue;
            round.TickConditions.Add(round.ApplyCondition(
                combatantId, combatantId, round.Config.GuardedCondition, duration: 0, abilityId: null));
        }
    }

    // ----- Phase 1: Movement -----

    private static List<MovementOutcome> ResolveMovementPhase(RoundContext round, int tick)
    {
        round.AbilityCellsMoved.Clear();
        round.TickReactions.Clear();
        round.PassiveUsedThisTick.Clear();
        // Where everyone stands as the phase starts: a move to a target heads for this position.
        var startPositions = new Dictionary<string, GridPosition>(round.Positions);
        var movers = new List<Mover>();
        foreach (var (combatantId, queue) in round.Plans)
        {
            if (!round.Acts(combatantId)) continue;
            var action = ActionAt(queue, tick);
            if (action?.Type == ActionType.Ability)
            {
                if (round.TickAbilities.TryGetValue(combatantId, out var active)
                    && AbilityMover(round, combatantId, active, startPositions) is { } abilityMover)
                    movers.Add(abilityMover);
                continue;
            }
            if (action?.Type is not (ActionType.Move or ActionType.Disengage) || action.TargetCell is not { } target) continue;

            // Rooted (C8): the move doesn't happen, and is reported as blocked.
            if (ConditionMath.BlockingCondition(round.Conditions[combatantId], BlockKind.Move) is { } root)
            {
                round.TickBlocked.Add(new BlockedAction(combatantId, action, root.Id, BlockKind.Move));
                continue;
            }

            // A combatant with no map position isn't on the map, so it can't move.
            if (!round.Positions.TryGetValue(combatantId, out var start)) continue;

            // Re-check the move against the rules (PlanningService also validates it): the path (SPRINT_3M M8,
            // routed from where everyone stands as the tick starts) stops before a step the mover's movement points
            // left can't pay for (all moves share MovementRange points, roadmap 3B.2 / M20, changed by conditions at the
            // start of the round, C6).
            var mover = round.Combatants[combatantId];
            int pointsLeft = round.MovementRange[combatantId] - round.MovementSpent.GetValueOrDefault(combatantId);
            var (route, routeBlockedBy, obstacles) = RoutePath(round, combatantId, start, target, startPositions);
            var (path, stepCosts) = LegalPrefix(route, round.State.Map, obstacles, Math.Max(0, pointsLeft));

            // A move to the combatant's own cell is a mover with a one-cell path: it never steps,
            // blocks like any stationary occupant, and still reports a (stay-put) result.
            movers.Add(new Mover(combatantId, path, stepCosts, mover.Speed)
            {
                Disengaging = action.Type == ActionType.Disengage, RouteBlockedBy = routeBlockedBy,
            });
        }

        if (movers.Count == 0) return [];
        // A combatant whose own action this tick moves it can't make opportunity attacks this tick (SPRINT_3B6 X5).
        var moving = movers.Select(m => m.CombatantId).ToHashSet();

        var byId = movers.ToDictionary(m => m.CombatantId);
        int maxSteps = movers.Max(m => m.FullPath.Count - 1);

        // Lockstep: every mover takes step 1, then step 2, ... (TICK_RESOLUTION Decision 6).
        for (int step = 0; step < maxSteps; step++)
        {
            var active = movers.Where(m => !m.Stopped && m.CurrentStep < m.FullPath.Count - 1).ToList();
            if (active.Count == 0) break;

            var desired = active.ToDictionary(m => m.CombatantId, m => m.FullPath[m.CurrentStep + 1]);
            var blocked = new HashSet<string>();

            // Mover-vs-mover: several movers claim the same cell this step.
            foreach (var group in desired.GroupBy(kv => kv.Value).Where(g => g.Count() > 1))
            {
                var claimants = group.Select(kv => kv.Key).ToList();
                var bySpeed = claimants.OrderByDescending(id => byId[id].Speed).ToList();
                int highest = byId[bySpeed[0]].Speed;
                int second = byId[bySpeed[1]].Speed;

                if (highest == second)
                {
                    // Tied speed (top two only) — all claimants stop.
                    foreach (var id in claimants)
                    {
                        blocked.Add(id);
                        byId[id].BlockedBy = claimants.First(other => other != id);
                    }
                }
                else
                {
                    // Higher Speed wins (DESIGN_SPIKE / TICK_RESOLUTION): the fastest claimant
                    // takes the cell regardless of plan order; everyone else is blocked by it.
                    foreach (var id in bySpeed.Skip(1))
                    {
                        blocked.Add(id);
                        byId[id].BlockedBy = bySpeed[0];
                    }
                }
            }

            // Mover-vs-occupant (SPRINT_3M B1, B3): settled for the whole step at once, so plan order doesn't
            // matter. A block can block whoever wanted to follow the blocked mover, so repeat until nothing changes.
            // Blocks only ever grow, so the result is the same whichever order the movers are looked at.
            var stepPlan = new StepPlan(desired, blocked);
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var (moverId, nextCell) in desired)
                {
                    if (blocked.Contains(moverId) || CanEnter(round, moverId, nextCell, stepPlan, out var holder)) continue;
                    blocked.Add(moverId);
                    byId[moverId].BlockedBy = holder;
                    changed = true;
                }
            }

            var stepped = new List<(Mover Mover, GridPosition From, GridPosition To)>();
            foreach (var mover in active)
            {
                if (blocked.Contains(mover.CombatantId))
                {
                    mover.Stopped = true;
                }
                else
                {
                    stepped.Add((mover, mover.FullPath[mover.CurrentStep], mover.FullPath[mover.CurrentStep + 1]));
                    mover.CurrentStep++;
                    round.Positions[mover.CombatantId] = mover.FullPath[mover.CurrentStep];
                    // Only steps actually taken use up the movement budget, at their cost (M20); an ability's own
                    // movement (Dash) doesn't.
                    if (mover.UsesBudget)
                        round.MovementSpent[mover.CombatantId] = round.MovementSpent.GetValueOrDefault(mover.CombatantId)
                            + mover.StepCosts[mover.CurrentStep - 1];
                }
            }

            // The reaction hook (SPRINT_3B6 X1, X3): everything this step provoked resolves now, as one batch.
            ResolveStepReactions(round, step + 1, stepped, moving);
            AssertOccupancy(round, moving);
        }

        BackUpOffSharedCells(round, byId);
        AssertOccupancy(round, moving: null);

        foreach (var m in movers.Where(m => m.AbilityId is not null))
            round.AbilityCellsMoved[m.CombatantId] = m.CurrentStep;

        return movers.Select(m =>
        {
            // A route cut short by combatants in the way at the start of the tick (M8) counts as blocked by the first of
            // them, like a move stopped mid-walk.
            bool routeShort = !m.Fell && !m.Stopped && m.RouteBlockedBy is not null;
            bool blocked = (m.Stopped && !m.Fell) || routeShort;
            return new MovementOutcome(
                m.CombatantId,
                m.FullPath.Take(m.CurrentStep + 1).ToList(),
                m.FullPath[m.CurrentStep],
                blocked,
                m.Fell ? null : m.Stopped ? m.BlockedBy : m.RouteBlockedBy,
                m.AbilityId,
                m.Fell ? StopReason.Fell : blocked ? StopReason.Blocked : StopReason.None,
                m.Disengaging);
        }).ToList();
    }

    /// <summary>One lockstep step's proposals: each active mover's next cell, and who is blocked so far.</summary>
    private sealed record StepPlan(IReadOnlyDictionary<string, GridPosition> Desired, IReadOnlySet<string> Blocked);

    /// <summary>
    /// Whether a mover may step into <paramref name="cell"/> this step (SPRINT_3M B1), judged against everyone
    /// standing in it now. <paramref name="blockedBy"/> names whoever stops it.
    /// <list type="bullet">
    /// <item>A body (Downed, Stable or Dead, ally or enemy) never blocks (3M PR 5, M20): it costs extra movement to step
    /// onto (in the route's step costs), and nobody ends a move there (B2, <see cref="BackUpOffSharedCells"/>).</item>
    /// <item>An ally never blocks: the mover passes through, but can't end its move there (B2,
    /// <see cref="BackUpOffSharedCells"/>).</item>
    /// <item>An enemy (or anyone with no team) blocks unless it leaves the cell this same step, and not onto the
    /// mover's cell: one combatant may follow another down a line, but enemies can't swap head-on (quirk 2 now
    /// applies to allies only).</item>
    /// </list>
    /// Contested cells (two movers entering one cell) are settled by Speed before this, and are team-blind.
    /// Later, a pass-through-enemies effect would lift the enemy rule here.
    /// </summary>
    private static bool CanEnter(RoundContext round, string moverId, GridPosition cell, StepPlan step, out string? blockedBy)
    {
        var mover = round.Combatants[moverId];
        var moverAt = round.Positions[moverId];
        foreach (var (occupantId, pos) in round.Positions)
        {
            if (occupantId == moverId || pos != cell || round.IsOut(occupantId)) continue;
            var relation = Relations.Between(mover, round.Combatants[occupantId]);
            if (relation == Relation.Ally) continue;
            bool leaves = step.Desired.TryGetValue(occupantId, out var theirNext)
                && !step.Blocked.Contains(occupantId)
                && theirNext != moverAt;
            if (leaves) continue;
            blockedBy = occupantId;
            return false;
        }
        blockedBy = null;
        return true;
    }

    /// <summary>
    /// SPRINT_3M B2: nobody ends a move on someone else's cell. Whoever reached a shared cell first keeps it (a start
    /// cell counts as reached at step 0, so someone who didn't move is never displaced); everyone else there backs up
    /// along the path it walked, one cell at a time, which can push a later arrival off its cell in turn. It always
    /// ends: at worst everyone is back on their start cells, which were all different. A mover a reaction dropped
    /// backs up the same way (its body lands on the last free cell it passed). A body's cell counts as taken (it was
    /// there first, 3M PR 5). Steps backed off don't count toward the movement budget; the reported path ends where the mover ends, and it's reported as blocked by the keeper.
    /// Reactions already resolved at steps it backs up from still happened.
    /// </summary>
    private static void BackUpOffSharedCells(RoundContext round, Dictionary<string, Mover> movers)
    {
        // Steps are taken every step until a mover stops, so path index = the step a cell was reached.
        int ReachedAt(string id) => movers.TryGetValue(id, out var m) ? m.CurrentStep : 0;
        var order = round.State.Combatants.Select((c, i) => (c.Id, i)).ToDictionary(t => t.Id, t => t.i);

        // Cells two combatants already shared when the tick started (a state saved before the stacking fix): left as
        // they are rather than failing the round. The debug assertion still flags them in tests.
        var stuck = new HashSet<GridPosition>();
        while (round.Positions.GroupBy(kv => kv.Value).FirstOrDefault(g => g.Count() > 1 && !stuck.Contains(g.Key)) is { } shared)
        {
            var here = shared.Select(kv => kv.Key)
                .OrderBy(ReachedAt)
                .ThenBy(id => order.GetValueOrDefault(id, int.MaxValue))
                .ToList();
            var keeper = here[0];
            bool backedUp = false;
            foreach (var id in here.Skip(1))
            {
                if (!movers.TryGetValue(id, out var mover) || mover.CurrentStep == 0) continue;
                backedUp = true;
                mover.CurrentStep--;
                round.Positions[id] = mover.FullPath[mover.CurrentStep];
                if (mover.UsesBudget) round.MovementSpent[id] -= mover.StepCosts[mover.CurrentStep];
                if (!mover.Fell)
                {
                    mover.Stopped = true;
                    mover.BlockedBy = keeper;
                }
            }
            if (!backedUp) stuck.Add(shared.Key);
        }
    }

    /// <summary>
    /// SPRINT_3M B4, checked in debug builds (tests): after a movement step, two combatants share a cell only if
    /// at least one of them is moving this tick and they're allies or the other is a body (3M PR 5); after the phase (<paramref name="moving"/> null),
    /// nobody shares a cell.
    /// </summary>
    [System.Diagnostics.Conditional("DEBUG")]
    private static void AssertOccupancy(RoundContext round, HashSet<string>? moving)
    {
        foreach (var shared in round.Positions.GroupBy(kv => kv.Value).Where(g => g.Count() > 1))
        {
            var ids = shared.Select(kv => kv.Key).ToList();
            for (int i = 0; i < ids.Count; i++)
                for (int j = i + 1; j < ids.Count; j++)
                {
                    bool allowed = moving is not null
                        && (Relations.Between(round.Combatants[ids[i]], round.Combatants[ids[j]]) == Relation.Ally
                            || (moving.Contains(ids[i]) && round.IsOut(ids[j]))
                            || (moving.Contains(ids[j]) && round.IsOut(ids[i])))
                        && (moving.Contains(ids[i]) || moving.Contains(ids[j]));
                    if (!allowed)
                        throw new InvalidOperationException(
                            $"Combatants {ids[i]} and {ids[j]} share cell {shared.Key} {(moving is null ? "after the movement phase" : "after a step")}.");
                }
        }
    }

    // ----- Reactions at a movement step (3B.6) -----

    /// <summary>
    /// Everything one lockstep step provoked (SPRINT_3B6 X1–X3, X12), resolved as one batch:
    /// <list type="bullet">
    /// <item>Passive opportunity attacks (X2, X5): a mover that isn't disengaging and steps from a cell within an enemy's
    /// melee reach to one outside it gives that enemy a free melee weapon hit, if the enemy is standing, not stopped from
    /// acting (Stunned), makes opportunity attacks, isn't moving this tick itself and hasn't already reacted this tick.</item>
    /// <item>Prepared movement triggers (X12): a watcher whose trigger the step meets (an enemy entering its reach, or
    /// moving within its range; disengaging doesn't help) resolves its ability's attacks on the mover and stops watching.</item>
    /// </list>
    /// Movers in plan order, then reactors in combatant order (a reactor's opportunity attack before its prepared one);
    /// each attack rolls d20 then damage. The step's reactions are one netted batch, then the 0-HP check: a mover
    /// dropped here stops on the cell it reached.
    /// </summary>
    private static void ResolveStepReactions(
        RoundContext round, int step, List<(Mover Mover, GridPosition From, GridPosition To)> stepped, HashSet<string> moving)
    {
        if (stepped.Count == 0) return;
        int reach = round.Config.MeleeReach;
        var fired = new List<(string ReactorId, string TriggerId, ReactionKind Kind, AbilityDefinition? Ability, PendingAttack? Attack)>();
        var hpDeltas = new Dictionary<string, int>();
        foreach (var (mover, from, to) in stepped)
        {
            var moverState = round.Combatants[mover.CombatantId];
            foreach (var reactor in round.State.Combatants)
            {
                if (reactor.Id == mover.CombatantId
                    || round.IsOut(reactor.Id)
                    || round.IsWinded(reactor.Id) // too tired to react (SPRINT_STAMINA_PROTOTYPE T5)
                    || Relations.Between(reactor, moverState) != Relation.Enemy
                    || !round.Positions.TryGetValue(reactor.Id, out var at))
                    continue;
                // A Hidden mover goes unnoticed (SPRINT_3C H5): no opportunity attacks, no Brace or Overwatch.
                if (round.HiddenFrom(reactor.Id, mover.CombatantId)) continue;

                if (!mover.Disengaging
                    && reactor.Profile.OpportunityAttacks
                    && !moving.Contains(reactor.Id)
                    && !round.PassiveUsedThisTick.Contains(reactor.Id)
                    && !ConditionMath.IsBlocked(round.Conditions[reactor.Id], BlockKind.All)
                    && Elevation.InMeleeReach(round.State.Map, at, from, reach) // leaving its melee reach (M21 #7)
                    && !Elevation.InMeleeReach(round.State.Map, at, to, reach)
                    && LineOfSight.Clear(round.State.Map, at, from)) // it must see the cell the mover leaves (M14)
                {
                    round.PassiveUsedThisTick.Add(reactor.Id);
                    round.SpendStamina(reactor.Id, round.Config.Stamina?.AttackCost ?? 0);
                    fired.Add((reactor.Id, mover.CombatantId, ReactionKind.Opportunity, null,
                        RollAttack(round, hpDeltas, reactor.Id, mover.CombatantId, ActionType.MeleeAttack,
                            AttackKind.Melee, DamageSpec.Weapon, accuracyBonus: 0, WastedReason.None, ability: null,
                            tags: OpportunityTags)));
                }

                if (round.Watching.TryGetValue(reactor.Id, out var watch)
                    && MovementTriggerMet(round.State.Map, watch.Trigger!, at, from, to, reach))
                {
                    round.Watching.Remove(reactor.Id); // fires once (X9)
                    if (round.Config.Stamina is { } rules) round.SpendStamina(reactor.Id, StaminaMath.Cost(watch, rules));
                    var attacks = watch.Effects.OfType<AttackEffect>().ToList();
                    if (attacks.Count == 0)
                        fired.Add((reactor.Id, mover.CombatantId, ReactionKind.Prepared, watch, null));
                    foreach (var attack in attacks)
                        fired.Add((reactor.Id, mover.CombatantId, ReactionKind.Prepared, watch,
                            RollAttack(round, hpDeltas, reactor.Id, mover.CombatantId, AttackActionType(attack.Roll),
                                attack.Roll, attack.Damage, attack.AccuracyBonus, WastedReason.None, watch)));
                }
            }
        }
        if (fired.Count == 0) return;

        var hpBefore = new Dictionary<string, int>(round.Hp);
        foreach (var (targetId, delta) in hpDeltas)
            round.Hp[targetId] += delta;
        var fell = new HashSet<string>();
        ResolveFalls(round, fell);
        round.SettleStamina();

        foreach (var (mover, _, _) in stepped)
            if (fell.Contains(mover.CombatantId))
                mover.Stopped = mover.Fell = true;

        foreach (var f in fired)
            round.TickReactions.Add(new ReactionOutcome(f.ReactorId, f.TriggerId, f.Kind, f.Ability?.Id, step,
                f.Attack is null ? null : ToOutcome(round, f.Attack, hpBefore, fell)));
        // A reaction from hiding reveals the reactor (SPRINT_3C H4), once its batch has been rolled (with the ambush bonus).
        foreach (var f in fired)
            round.Reveal(f.ReactorId, step);
    }

    /// <summary>
    /// Whether a movement step from <paramref name="from"/> to <paramref name="to"/> meets a prepared movement trigger of a
    /// watcher standing at <paramref name="at"/> (SPRINT_3B6 X12): the watcher must also see the mover's new cell
    /// (SPRINT_3M M14). Attack triggers never fire here.
    /// </summary>
    private static bool MovementTriggerMet(
        BattleMap map, ReactionTrigger trigger, GridPosition at, GridPosition from, GridPosition to, int reach) =>
        trigger.Kind switch
        {
            // Melee reach counts heights (SPRINT_3M M21 #7); a range gets the high-ground bonus (#8).
            TriggerKind.EnemyEntersReach => !Elevation.InMeleeReach(map, at, from, reach) && Elevation.InMeleeReach(map, at, to, reach),
            TriggerKind.EnemyMovesWithin => trigger.Range is { } range
                ? Elevation.WithinRange(map, at, to, range)
                : Elevation.InMeleeReach(map, at, to, reach),
            _ => false,
        } && LineOfSight.Clear(map, at, to);

    /// <summary>The action type an attack effect is reported as.</summary>
    private static ActionType AttackActionType(AttackKind roll) => roll switch
    {
        AttackKind.Melee => ActionType.MeleeAttack,
        AttackKind.Ranged => ActionType.RangedAttack,
        _ => ActionType.Ability,
    };

    /// <summary>Source tags of an opportunity attack, for damage-taken modifiers (SPRINT_3B6 X5).</summary>
    private static readonly string[] OpportunityTags = ["melee", "opportunity"];

    private static AttackOutcome ToOutcome(RoundContext round, PendingAttack a, Dictionary<string, int> hpBefore, HashSet<string> fell) =>
        new(a.AttackerId,
            a.TargetId,
            a.Type,
            a.Hit,
            a.Damage,
            a.IsCrit,
            TargetHpBefore: hpBefore.GetValueOrDefault(a.TargetId, 0),
            TargetHpAfter: round.Hp.GetValueOrDefault(a.TargetId, 0),
            TargetDefeated: fell.Contains(a.TargetId),
            a.Wasted,
            a.Roll,
            TargetStatus: round.Status.GetValueOrDefault(a.TargetId, CombatantStatus.Standing),
            FinishingBlow: a.Finishing,
            AbilityId: a.AbilityId,
            MoveBonus: a.MoveBonus,
            ConditionDamage: a.ConditionDamage,
            InterceptedFromId: a.InterceptedFromId)
        {
            ChannelingDamage = a.ChannelingDamage,
            TraitDamage = a.TraitDamage,
            TraitDamageName = a.TraitDamageName,
            AmbushDamage = a.AmbushDamage,
            Defended = a.Defended,
            StaminaDamage = a.StaminaDamage,
            WindedDamage = a.WindedDamage,
            DamageAbsorbed = a.DamageAbsorbed,
        };

    /// <summary>
    /// The mover for an ability's move effect (ABILITIES.md A5, A7), or null if it has none or the
    /// caster isn't on the map. A move to a cell walks toward the planned cell; a move to a target
    /// walks to the free cell in melee reach of where the target stood as the phase began, closest
    /// to the caster (staying put if already in reach, or if the target is unknown, off the map,
    /// beyond the ability's range or has no free cell next to it). Either way the walk is capped at
    /// the effect's <see cref="MoveEffect.MaxCells"/> movement points (M20), the points left if it
    /// <see cref="MoveEffect.UsesMovementBudget"/>, and the grid edge.
    /// </summary>
    private static Mover? AbilityMover(
        RoundContext round, string casterId, ActiveAbility active, IReadOnlyDictionary<string, GridPosition> startPositions)
    {
        if (active.Ability.Move is not { } move) return null;
        if (!round.Positions.TryGetValue(casterId, out var start)) return null;
        // Rooted (C8): the ability's move doesn't happen; its other effects resolve from where the caster stands.
        if (ConditionMath.IsBlocked(round.Conditions[casterId], BlockKind.Move)) return null;

        var destination = start;
        if (move.To == MoveTo.Cell)
        {
            if (active.Action.TargetCell is { } cell) destination = cell;
        }
        else if (active.Action.TargetCombatantId is { } targetId
                 && startPositions.TryGetValue(targetId, out var targetAt)
                 && Elevation.WithinRange(round.State.Map, start, targetAt, active.Ability.Targeting.Range)
                 && LineOfSight.Clear(round.State.Map, start, targetAt)) // checked when the move starts, as range is (M14)
        {
            destination = DestinationNear(start, targetAt, round.Config.MeleeReach, round.State.Map,
                c => !startPositions.Values.Contains(c), ObstaclesFor(round, casterId, startPositions)) ?? start;
        }

        var caster = round.Combatants[casterId];
        int points = move.MaxCells;
        if (move.UsesMovementBudget)
            points = Math.Min(points, round.MovementRange[casterId] - round.MovementSpent.GetValueOrDefault(casterId));
        var (route, routeBlockedBy, obstacles) = RoutePath(round, casterId, start, destination, startPositions);
        var (path, stepCosts) = LegalPrefix(route, round.State.Map, obstacles, Math.Max(0, points));
        return new Mover(casterId, path, stepCosts, caster.Speed)
        {
            AbilityId = active.Ability.Id, UsesBudget = move.UsesMovementBudget, Disengaging = move.Disengage,
            RouteBlockedBy = routeBlockedBy,
        };
    }

    /// <summary>
    /// Where a move to a target ends (ABILITIES.md A5, SPRINT_3M M11): <paramref name="from"/> if it is already within
    /// <paramref name="reach"/> of <paramref name="target"/>; otherwise the free floor cell within reach of the target
    /// that is cheapest to walk to from <paramref name="from"/> (around walls and <paramref name="obstacles"/>; cells
    /// with no path are skipped), ties to the cell most in line with the target (smallest |dx| + |dy|), then
    /// top-to-bottom, left-to-right. On an open map the path cost is the Chebyshev distance, as before 3M.
    /// Null when no such cell is free and reachable. Shared by the resolver, <see cref="PlanValidator"/> (estimates)
    /// and <see cref="EnemyAi"/>.
    /// </summary>
    public static GridPosition? DestinationNear(
        GridPosition from, GridPosition target, int reach, BattleMap map, Func<GridPosition, bool> isFree,
        PathObstacles? obstacles = null)
    {
        if (Elevation.InMeleeReach(map, from, target, reach)) return from;
        Dictionary<GridPosition, int>? costs = null;
        GridPosition? best = null;
        (int, int, int, int) bestKey = default;
        for (int y = target.Y - reach; y <= target.Y + reach; y++)
            for (int x = target.X - reach; x <= target.X + reach; x++)
            {
                var cell = new GridPosition(x, y);
                if (cell == target || !map.IsPassable(cell) || !isFree(cell)) continue;
                if (!Elevation.InMeleeReach(map, cell, target, reach)) continue; // not across a cliff (M21 #7)
                costs ??= Pathfinder.Reachable(map, from, int.MaxValue, obstacles);
                if (!costs.TryGetValue(cell, out var cost)) continue;
                var key = (cost, Math.Abs(x - target.X) + Math.Abs(y - target.Y), y, x);
                if (best is null || key.CompareTo(bestKey) < 0) (best, bestKey) = (cell, key);
            }
        return best;
    }

    /// <summary>
    /// The path a move walks (SPRINT_3M M8): around walls and standing enemies, through allies and (at a cost) bodies,
    /// cheapest by movement points (M20), routed from
    /// <paramref name="positions"/> (where everyone stands as the tick starts; nobody re-routes mid-tick). If combatants
    /// wall the target off it goes to the reachable cell closest to it, and <c>BlockedBy</c> names the first of them on
    /// the map's own path to the target (so the move is still reported as blocked by someone); if the map does, it stays
    /// put.
    /// </summary>
    private static (List<GridPosition> Path, string? BlockedBy, PathObstacles Obstacles) RoutePath(
        RoundContext round, string moverId, GridPosition start, GridPosition target, IReadOnlyDictionary<string, GridPosition> positions)
    {
        var map = round.State.Map;
        var obstacles = ObstaclesFor(round, moverId, positions);
        if (Pathfinder.Path(map, start, target) is not { } open) return ([start], null, obstacles);
        var path = Pathfinder.PathToward(map, start, target, obstacles);
        if (path[^1] == target) return (path, null, obstacles);
        int at = open.FindIndex(1, obstacles.Blocked.Contains);
        if (at < 0) return (path, null, obstacles);
        var blocker = positions.Where(kv => kv.Key != moverId && kv.Value == open[at])
            .Select(kv => kv.Key).OrderBy(id => round.IsOut(id) ? 1 : 0).FirstOrDefault();
        return (path, blocker, obstacles);
    }

    /// <summary>What a mover's path has to respect: everyone else at <paramref name="positions"/> (SPRINT_3M M8).</summary>
    private static PathObstacles ObstaclesFor(RoundContext round, string moverId, IReadOnlyDictionary<string, GridPosition> positions) =>
        PathObstacles.For(round.Combatants[moverId],
            positions.Where(kv => kv.Key != moverId && round.Combatants.ContainsKey(kv.Key)
                                  && !round.HiddenFrom(moverId, kv.Key)) // walks into a Hidden enemy it doesn't know of (H5)
                .Select(kv => (round.Combatants[kv.Key], kv.Value, round.IsOut(kv.Key))));

    // ----- Phase 2: Attacks -----

    private sealed record PendingAttack(
        string AttackerId, string TargetId, ActionType Type, WastedReason Wasted, bool Hit, int Damage, bool IsCrit,
        AttackRoll? Roll, bool Finishing, string? AbilityId, int MoveBonus, int ConditionDamage)
    {
        /// <summary>An Intercept made this attack on <see cref="TargetId"/> instead of this ally (3B.6 PR 3).</summary>
        public string? InterceptedFromId { get; init; }

        /// <summary>How much Channeling changed the damage (SPRINT_3M M18 (d)).</summary>
        public int ChannelingDamage { get; init; }

        /// <summary>How much always-on traits changed the damage, and who to credit (SPRINT_H2_1 T4).</summary>
        public int TraitDamage { get; init; }
        public string? TraitDamageName { get; init; }

        /// <summary>Extra damage for attacking from hiding (SPRINT_H2_1 T8: Ambusher).</summary>
        public int AmbushDamage { get; init; }

        // Stamina rules (SPRINT_STAMINA_PROTOTYPE T6, T7), as on AttackOutcome.
        public DefenceResult Defended { get; init; }
        public int StaminaDamage { get; init; }
        public int WindedDamage { get; init; }
        public int DamageAbsorbed { get; init; }
    }

    private sealed record PendingHeal(
        string HealerId, string TargetId, string AbilityId, WastedReason Reason, int Amount, bool CanRevive, int ChannelingHealing = 0)
    {
        public bool Wasted => Reason != WastedReason.None;
    }

    /// <summary>
    /// One attack of the tick's Attack phase, collected (with its reach check) before anything is rolled, so attack
    /// triggers can change it first (3B.6 PR 3, SPRINT_3B6 X13).
    /// </summary>
    /// <param name="SingleTarget">A basic attack or a <see cref="TargetKind.Combatant"/> ability: Intercept can take it.</param>
    private sealed record AttackIntent(
        string AttackerId, string TargetId, ActionType Type, AttackKind Kind, DamageSpec Damage, int AccuracyBonus,
        WastedReason Wasted, AbilityDefinition? Ability, int CellsMoved, bool SingleTarget)
    {
        public string? InterceptedFromId { get; init; }

        /// <summary>
        /// Made from hiding (SPRINT_3C H6): the attacker is Hidden from the target's side as the phase starts, so the target's
        /// attack triggers (Parry, Intercept) don't fire against it.
        /// </summary>
        public bool Ambush { get; init; }
        public int ReactionDodge { get; init; }
    }

    /// <summary>One heal of the tick's Attack phase, collected before anything is rolled (rolls keep plan order).</summary>
    private sealed record HealIntent(string HealerId, string TargetId, HealEffect Heal, WastedReason Wasted, AbilityDefinition Ability);

    /// <summary>
    /// Attacks and heals (ABILITIES.md A8) are one batch: every attack and heal is collected first, with its reach
    /// check, in plan order (then effect order, then target order within an ability); attack triggers run on that list
    /// (3B.6 PR 3: Intercept, then Parry); then dice are rolled in the same order, and all damage and healing is netted
    /// together before anyone falls or gets back up.
    /// </summary>
    private static (List<AttackOutcome>, List<HealOutcome>) ResolveAttackPhase(RoundContext round, int tick)
    {
        var items = new List<object>(); // AttackIntent | HealIntent, in roll order
        round.TickRedirects.Clear();
        round.TickStartStatus.Clear();
        foreach (var (id, status) in round.Status) round.TickStartStatus[id] = status;

        foreach (var (attackerId, queue) in round.Plans)
        {
            if (!round.Acts(attackerId)) continue;
            var action = ActionAt(queue, tick);
            switch (action?.Type)
            {
                case ActionType.MeleeAttack:
                case ActionType.RangedAttack:
                {
                    bool melee = action.Type == ActionType.MeleeAttack;
                    // Ranged attacks have unlimited range in 3A; melee needs reach after movement.
                    var wasted = CheckAttackTarget(round, attackerId, action.TargetCombatantId ?? "",
                        targeting: null, range: melee ? round.Config.MeleeReach : null, WastedReason.OutOfMeleeReach, melee);
                    items.Add(new AttackIntent(attackerId, action.TargetCombatantId ?? "", action.Type,
                        melee ? AttackKind.Melee : AttackKind.Ranged, DamageSpec.Weapon, 0, wasted, null, 0, SingleTarget: true));
                    break;
                }
                case ActionType.Ability when round.TickAbilities.TryGetValue(attackerId, out var active):
                {
                    var ability = active.Ability;
                    // Channeled effects (SPRINT_3M M18) are decided where the caster stands after the tick's movement; one
                    // that needs Channeling and doesn't get it does nothing (its cooldown has started).
                    bool channeled = ChanneledTriggers(round, attackerId, ability);
                    if (ability.RequiresChanneling && !channeled)
                    {
                        round.TickUses[active.UseIndex] = round.TickUses[active.UseIndex] with { WastedReason = WastedReason.NotChanneling };
                        round.TickTargets[attackerId] = [];
                        break;
                    }
                    if (channeled) round.TickChanneled.Add(attackerId);
                    var targets = ResolveTargets(round, attackerId, active);
                    round.TickTargets[attackerId] = targets; // the Effects phase applies conditions to the same targets
                    foreach (var effect in EffectsOf(ability, channeled))
                    {
                        switch (effect)
                        {
                            case AttackEffect attack:
                                var type = AttackActionType(attack.Roll);
                                // An ability that moves checks its range when the move starts; its melee
                                // attack then needs melee reach from where the move ended (Charge).
                                int reach = ability.Move is not null && attack.Roll == AttackKind.Melee
                                    ? round.Config.MeleeReach
                                    : ability.Targeting.Range;
                                int moved = round.AbilityCellsMoved.GetValueOrDefault(attackerId);
                                foreach (var targetId in targets)
                                {
                                    var wasted = CheckAttackTarget(round, attackerId, targetId,
                                        ability.Targeting, reach, WastedReason.OutOfRange, attack.Roll == AttackKind.Melee);
                                    items.Add(new AttackIntent(attackerId, targetId, type, attack.Roll, attack.Damage,
                                        attack.AccuracyBonus, wasted, ability, moved,
                                        SingleTarget: ability.Targeting.Kind == TargetKind.Combatant));
                                }
                                break;
                            case HealEffect heal:
                                foreach (var targetId in targets)
                                    items.Add(new HealIntent(attackerId, targetId, heal,
                                        CheckHealTarget(round, attackerId, targetId, ability.Targeting, heal), ability));
                                break;
                        }
                    }
                    break;
                }
            }
        }

        for (int i = 0; i < items.Count; i++)
            if (items[i] is AttackIntent intent && round.HiddenFrom(intent.TargetId, intent.AttackerId))
                items[i] = intent with { Ambush = true };

        ResolveAttackTriggers(round, items);
        SpendOnActions(round, tick);

        var pending = new List<PendingAttack>();
        var heals = new List<PendingHeal>();
        var hpDeltas = new Dictionary<string, int>(); // targetId → net delta (negative = damage)
        foreach (var item in items)
        {
            if (item is HealIntent h)
            {
                heals.Add(RollHeal(round, hpDeltas, h.HealerId, h.TargetId, h.Heal, h.Wasted, h.Ability));
                continue;
            }
            var a = (AttackIntent)item;
            var rolled = RollAttack(round, hpDeltas, a.AttackerId, a.TargetId, a.Type, a.Kind, a.Damage, a.AccuracyBonus,
                a.Wasted, a.Ability, a.CellsMoved, reactionDodge: a.ReactionDodge) with { InterceptedFromId = a.InterceptedFromId };
            pending.Add(rolled);
            // A blow that got through a block counts for the ability's conditions (SPRINT_STAMINA_PROTOTYPE T7).
            if (a.Ability is not null && (rolled.Hit || rolled is { Defended: DefenceResult.Blocked, Damage: > 0 }))
                (round.TickHits.TryGetValue(a.AttackerId, out var hits) ? hits : round.TickHits[a.AttackerId] = []).Add(a.TargetId);
        }

        // Snapshot, then apply all deltas as one netted batch (DESIGN_SPIKE Decision 3). Anyone
        // healed is capped at MaxHp after netting: 18/20 taking 5 and healing 8 ends on 20.
        var hpBefore = new Dictionary<string, int>(round.Hp);
        foreach (var (targetId, delta) in hpDeltas)
            round.Hp[targetId] += delta;
        foreach (var h in heals.Where(h => !h.Wasted))
            round.Hp[h.TargetId] = Math.Min(round.Hp[h.TargetId], round.Combatants[h.TargetId].MaxHp);

        // Finishing blows land together with the damage: a Downed or Stable target that was hit dies,
        // even if a heal reached it in the same tick (the blow wins, ABILITIES.md A8).
        var fellThisTick = new HashSet<string>();
        foreach (var a in pending.Where(a => a.Finishing && a.Hit))
        {
            round.Hp[a.TargetId] = 0;
            if (round.Status[a.TargetId] == CombatantStatus.Dead) continue;
            round.SetStatus(a.TargetId, CombatantStatus.Dead);
            fellThisTick.Add(a.TargetId);
        }

        // Revives: a healed target that was Downed or Stable before this tick and still is stands
        // back up with the healed HP, and stops bleeding out. Their queue stays void this round.
        var revivedThisTick = new HashSet<string>();
        foreach (var h in heals.Where(h => !h.Wasted && h.CanRevive))
        {
            if (round.Status[h.TargetId] is not (CombatantStatus.Downed or CombatantStatus.Stable)) continue;
            if (round.Hp[h.TargetId] <= 0) continue;
            round.SetStatus(h.TargetId, CombatantStatus.Standing);
            round.Bleedout[h.TargetId] = 0;
            // If they fall again this round, that's a new fall: no finishing blow, no bleedout tick yet.
            round.OutAtStart.Remove(h.TargetId);
            round.DownedAtStart.Remove(h.TargetId);
            revivedThisTick.Add(h.TargetId);
            if (round.StaminaProfileOf(h.TargetId) is { } tired) round.Stamina[h.TargetId] = tired.Max / 2;
        }

        // The 0-HP check runs once, after ALL damage is applied — enables mutual kills
        // (DESIGN_SPIKE Decision 2).
        ResolveFalls(round, fellThisTick);
        round.SettleStamina();

        var attackOutcomes = pending.Select(a => ToOutcome(round, a, hpBefore, fellThisTick)).ToList();

        // An attack made from hiding reveals the attacker (SPRINT_3C H4): every attack of the batch had the ambush bonus.
        foreach (var a in pending.Where(a => a.Wasted == WastedReason.None))
            if (round.Combatants.TryGetValue(a.TargetId, out var target)
                && Relations.Between(round.Combatants[a.AttackerId], target) == Relation.Enemy)
                round.Reveal(a.AttackerId, 0);

        var healOutcomes = heals.Select(h => new HealOutcome(
            h.HealerId,
            h.TargetId,
            h.AbilityId,
            h.Amount,
            TargetHpBefore: hpBefore.GetValueOrDefault(h.TargetId, 0),
            TargetHpAfter: round.Hp.GetValueOrDefault(h.TargetId, 0),
            Revived: revivedThisTick.Contains(h.TargetId) && !h.Wasted,
            h.Reason,
            TargetStatus: round.Status.GetValueOrDefault(h.TargetId, CombatantStatus.Standing))
        {
            ChannelingHealing = h.ChannelingHealing,
        }).ToList();

        return (attackOutcomes, healOutcomes);
    }

    /// <summary>
    /// Attack triggers (3B.6 PR 3, SPRINT_3B6 X13), after the tick's movement and before any Attack-phase roll, on the
    /// collected attacks (a wasted one, e.g. out of reach, triggers nothing). Watchers in combatant order.
    /// <list type="number">
    /// <item><see cref="TriggerKind.AllyAttacked"/> with a <see cref="RedirectEffect"/> (Intercept): the first
    /// single-target attack in plan order by an enemy on an ally within the trigger's range is made on the watcher instead
    /// (reach waived). A redirected attack is no longer aimed at an ally, so no second Intercept takes it. An ability
    /// attack's targets for the Effects phase follow it.</item>
    /// <item><see cref="TriggerKind.Attacked"/> with a <see cref="ModifyIncomingEffect"/> (Parry), on the final targets:
    /// the watcher gets the extra Dodge against every matching attack on it this tick.</item>
    /// </list>
    /// A watcher that fires stops watching (X9) and is reported with step 0 and no attack.
    /// </summary>
    private static void ResolveAttackTriggers(RoundContext round, List<object> items)
    {
        if (round.Watching.Count == 0) return;
        var watchers = round.State.Combatants.Where(c => round.Watching.ContainsKey(c.Id) && !round.IsWinded(c.Id)).ToList();

        foreach (var watcher in watchers)
        {
            var watch = round.Watching[watcher.Id];
            if (watch.Trigger is not { Kind: TriggerKind.AllyAttacked } trigger || !watch.Effects.OfType<RedirectEffect>().Any())
                continue;
            int range = trigger.Range ?? round.Config.MeleeReach;
            int index = items.FindIndex(i => i is AttackIntent
            {
                Wasted: WastedReason.None, SingleTarget: true, InterceptedFromId: null, Ambush: false,
            } a
                && a.TargetId != watcher.Id
                && Relations.Between(watcher, round.Combatants[a.TargetId]) == Relation.Ally
                && Relations.Between(watcher, round.Combatants[a.AttackerId]) == Relation.Enemy
                && round.InMeleeReach(watcher.Id, a.TargetId, range) // stepping in: not across a cliff (M21 #7)
                && round.CanSee(watcher.Id, a.TargetId));
            if (index < 0) continue;

            var attack = (AttackIntent)items[index];
            items[index] = attack with { TargetId = watcher.Id, InterceptedFromId = attack.TargetId };
            if (attack.Ability is not null)
            {
                // The ability's other effects (a condition on a hit) follow the attack to the interceptor.
                round.TickTargets[attack.AttackerId] = [watcher.Id];
                round.TickRedirects[attack.AttackerId] = watcher.Id;
            }
            round.Watching.Remove(watcher.Id);
            round.Reveal(watcher.Id, 0); // a prepared reaction firing from hiding reveals (SPRINT_3C H4)
            round.TickReactions.Add(new ReactionOutcome(watcher.Id, attack.AttackerId, ReactionKind.Prepared, watch.Id, 0, null)
            {
                InterceptedFromId = attack.TargetId,
            });
        }

        foreach (var watcher in watchers)
        {
            if (!round.Watching.TryGetValue(watcher.Id, out var watch)
                || watch.Trigger is not { Kind: TriggerKind.Attacked } trigger)
                continue;
            int dodge = watch.Effects.OfType<ModifyIncomingEffect>().Sum(e => e.Dodge);
            var matching = items
                .Select((item, i) => (Item: item as AttackIntent, Index: i))
                .Where(x => x.Item is { Wasted: WastedReason.None, Ambush: false } a && a.TargetId == watcher.Id
                            && (trigger.AttackKind is null || a.Kind == trigger.AttackKind))
                .ToList();
            if (matching.Count == 0) continue;

            foreach (var (a, i) in matching)
                items[i] = a! with { ReactionDodge = a.ReactionDodge + dodge };
            round.Watching.Remove(watcher.Id);
            round.Reveal(watcher.Id, 0);
            round.TickReactions.Add(new ReactionOutcome(watcher.Id, matching[0].Item!.AttackerId, ReactionKind.Prepared, watch.Id, 0, null)
            {
                ReactionDodge = dodge,
            });
        }
    }

    /// <summary>
    /// The 0-HP check, shared by every tick's attacks and the end of round's periodic effects. It
    /// deliberately covers every combatant, not just the ones just hit: anyone standing at HP ≤ 0 falls
    /// however they got there. Those who can be downed go Downed and start bleeding out (their countdown
    /// starts next round); everyone else dies (3B.5). HP stops at 0. Falling clears conditions (C10).
    /// </summary>
    /// <param name="fell">Collects the ids of those who fell.</param>
    private static void ResolveFalls(RoundContext round, HashSet<string> fell)
    {
        foreach (var c in round.State.Combatants)
        {
            if (round.IsOut(c.Id) || round.Hp[c.Id] > 0) continue;
            round.Hp[c.Id] = 0;
            if (c.Profile.CanBeDowned)
            {
                round.SetStatus(c.Id, CombatantStatus.Downed);
                round.Bleedout[c.Id] = round.Config.BleedoutRounds;
            }
            else
            {
                round.SetStatus(c.Id, CombatantStatus.Dead);
            }
            fell.Add(c.Id);
        }
    }

    /// <summary>
    /// Whether a heal can reach a target right now (the heal side of <see cref="CheckAttackTarget"/>):
    /// the target exists → it's on the side the targeting allows → it isn't dead, and if it's down
    /// the heal can revive (or, for a downed-ally heal, it is Downed) → it's within range of the
    /// healer's current cell → the healer can see it. Unlike attacks, a heal reaches someone who went down earlier this round.
    /// </summary>
    private static WastedReason CheckHealTarget(
        RoundContext round, string healerId, string targetId, Targeting targeting, HealEffect heal)
    {
        if (!round.Combatants.TryGetValue(targetId, out var target))
            return WastedReason.InvalidTarget;
        if (!Relations.Matches(round.Combatants[healerId], target, targeting))
            return WastedReason.InvalidTargetType;
        if (round.HiddenFrom(healerId, targetId))
            return WastedReason.TargetHidden;

        var status = round.Status[targetId];
        if (status == CombatantStatus.Escaped)
            return WastedReason.TargetEscaped;
        if (status == CombatantStatus.Dead || (status != CombatantStatus.Standing && !heal.CanRevive))
            return WastedReason.TargetDefeated;
        if (targeting.Filter == TargetFilter.DownedAlly && status != CombatantStatus.Downed)
            return WastedReason.TargetNotDowned;

        if (healerId != targetId && !round.WithinRange(healerId, targetId, targeting.Range))
            return WastedReason.OutOfRange;
        if (healerId != targetId && !round.CanSee(healerId, targetId))
            return WastedReason.NoLineOfSight;
        return WastedReason.None;
    }

    /// <summary>
    /// Rolls one heal (unless wasted) and adds it to the tick's netting batch as a positive delta. A healer Channeling adds
    /// its affinities' healing done (a Mender, SPRINT_3M M17 (b)) at the power for this ability.
    /// </summary>
    private static PendingHeal RollHeal(
        RoundContext round, Dictionary<string, int> hpDeltas, string healerId, string targetId, HealEffect heal,
        WastedReason wasted, AbilityDefinition ability)
    {
        int amount = 0, channelingHealing = 0;
        if (wasted == WastedReason.None)
        {
            int rolled = heal.Die is { } die ? round.Dice.Roll(die.Sides) : 0;
            channelingHealing = Channeling.HealingDone(round.Combatants[healerId].Profile.Affinities, round.ActionPower(healerId, ability));
            amount = Math.Max(0, rolled + heal.Bonus + channelingHealing);
            hpDeltas[targetId] = hpDeltas.GetValueOrDefault(targetId, 0) + amount;
        }
        return new PendingHeal(healerId, targetId, ability.Id, wasted, amount, heal.CanRevive, channelingHealing);
    }

    /// <summary>
    /// The single place that decides whether an attacker can hit a target right now (ABILITIES.md
    /// A4): the target exists → it's on the side the targeting allows → it isn't already out of
    /// reach of attacks by status → it's within range of the attacker's current cell → nothing blocks
    /// the line of sight between them (SPRINT_3M M14, <see cref="LineOfSight"/>). Melee reach counts heights and a range
    /// gets the high-ground bonus (3M.4, <see cref="Elevation"/>); "the attacker can see the target" (3C.1) belongs here
    /// too. Nothing else in the resolver checks range.
    /// </summary>
    /// <param name="targeting">The ability's targeting, for its side filter; null for basic attacks (anyone).</param>
    /// <param name="range">Max Chebyshev distance, or null for unlimited (basic ranged attacks).</param>
    /// <param name="melee">A melee attack: <paramref name="range"/> is melee reach (no range bonus, not across a cliff).</param>
    /// <param name="outOfRange">The reason to report when the target is too far (basic melee keeps its own).</param>
    private static WastedReason CheckAttackTarget(
        RoundContext round, string attackerId, string targetId, Targeting? targeting, int? range, WastedReason outOfRange,
        bool melee)
    {
        if (!round.Combatants.TryGetValue(targetId, out var target))
            return WastedReason.InvalidTarget;
        if (targeting is not null && !Relations.Matches(round.Combatants[attackerId], target, targeting))
            return WastedReason.InvalidTargetType;

        if (round.Status[targetId] == CombatantStatus.Escaped)
            return WastedReason.TargetEscaped;
        // Damage within a tick is simultaneous, so nobody falls mid-phase (quirk 6). A target that
        // fell in an EARLIER tick is wasted as defeated — dead, or downed this round: finishing
        // blows must be planned, so only someone already Downed or Stable when the round began can
        // be finished off (3B.5). That way a queued second attack never kills a hero before allies
        // can react.
        if (round.Status[targetId] == CombatantStatus.Dead
            || (round.IsOut(targetId) && !round.OutAtStart.Contains(targetId)))
            return WastedReason.TargetDefeated;
        // A target that went into hiding earlier this round can't be found (SPRINT_3C H5).
        if (round.HiddenFrom(attackerId, targetId))
            return WastedReason.TargetHidden;

        // A combatant with no map position isn't on the map: it can't be reached by anything with a range.
        // Melee reach counts heights (no melee across a cliff); a range gets the high-ground bonus (SPRINT_3M M21 #7, #8).
        if (range is { } r && !(melee ? round.InMeleeReach(attackerId, targetId, r) : round.WithinRange(attackerId, targetId, r)))
            return outOfRange;
        if (!round.CanSee(attackerId, targetId))
            return WastedReason.NoLineOfSight;
        return WastedReason.None;
    }

    /// <summary>Rolls one attack (unless wasted) and adds its damage to the tick's netting batch.</summary>
    /// <param name="cellsMoved">Cells the same activation's move effect covered this tick (for <see cref="DamageSpec.BonusIfMoved"/>).</param>
    /// <param name="ability">The ability making the attack, or null for a basic attack (its tags filter damage-taken modifiers).</param>
    /// <param name="tags">Source tags to use instead of the ability's or the attack kind's (opportunity attacks).</param>
    /// <param name="reactionDodge">Extra Dodge for the target from its prepared reaction (Parry, 3B.6 PR 3).</param>
    private static PendingAttack RollAttack(
        RoundContext round, Dictionary<string, int> hpDeltas, string attackerId, string targetId, ActionType type,
        AttackKind kind, DamageSpec damage, int accuracyBonus, WastedReason wasted, AbilityDefinition? ability, int cellsMoved = 0,
        IReadOnlyCollection<string>? tags = null, int reactionDodge = 0)
    {
        bool hit = false, isCrit = false, finishing = false;
        int amount = 0, moveBonus = 0, conditionDamage = 0, channelingDamage = 0, ambushDamage = 0;
        AttackRoll? roll = null;
        DamageShares traits = default;
        StaminaResult stamina = default;
        if (wasted == WastedReason.None)
        {
            // Downed or Stable before this tick's attacks: any hit kills, with no damage roll.
            finishing = round.Status[targetId] != CombatantStatus.Standing;
            // Conditions as they stand now: anything applied in this tick's Effects phase counts from the
            // next tick (SPRINT_3B4 C6). Defend's Guarded, applied at the start of the tick, already counts.
            // Channeling where each stands now (after the tick's movement, or at the step for a reaction, SPRINT_3M M16):
            // the attacker's at the power for this attack, the target's at its cell's power.
            var mods = new AttackConditions(
                round.Conditions[attackerId], round.Conditions[targetId], tags ?? ConditionMath.AttackTags(ability, kind),
                round.ChannelingFor(attackerId, ability), round.ChannelingFor(targetId, null))
            {
                // Always-on traits (SPRINT_H2_1 T3), at each side's HP now (before the tick's netting).
                AttackerTraits = round.TraitsFor(attackerId),
                TargetTraits = round.TraitsFor(targetId),
            };
            // From hiding (SPRINT_3C H6): +2 to hit, plus the attacker's ambush hooks (SPRINT_H2_1 T8: Ambusher).
            var attacker = round.Combatants[attackerId];
            bool ambush = round.HiddenFrom(targetId, attackerId);
            var defence = finishing || kind == AttackKind.None ? null : DefenceOf(round, targetId, kind, ability);
            (hit, amount, isCrit, roll, moveBonus, conditionDamage, channelingDamage, traits, ambushDamage) = ComputeAttack(
                attacker, round.Combatants[targetId], kind, damage, accuracyBonus, round.Dice,
                mods, rollDamage: !finishing, cellsMoved, reactionDodge,
                heightAccuracy: round.HeightAccuracy(attackerId, targetId), // where each stands now (M21 #6)
                ambushAccuracy: ambush ? RulesConfig.AmbushAccuracy + attacker.Profile.AmbushAccuracyBonus : 0,
                ambushDamage: ambush ? attacker.Profile.AmbushDamageBonus : 0,
                defence: defence);
            if (defence is not null)
                (amount, stamina) = ResolveDefence(round, targetId, defence, roll!, hit, amount, StaminaMath.Impact(attacker.Profile, ability, defence.Rules), StaminaMath.IsSpell(ability));
            if ((hit || amount > 0) && !finishing)
                hpDeltas[targetId] = hpDeltas.GetValueOrDefault(targetId, 0) - amount;
        }
        return new PendingAttack(attackerId, targetId, type, wasted, hit, amount, isCrit, roll, finishing, ability?.Id, moveBonus, conditionDamage)
        {
            ChannelingDamage = channelingDamage,
            TraitDamage = traits.Amount,
            TraitDamageName = traits.Name,
            AmbushDamage = ambushDamage,
            Defended = stamina.Defended,
            StaminaDamage = stamina.StaminaDamage,
            WindedDamage = stamina.WindedDamage,
            DamageAbsorbed = stamina.Absorbed,
        };
    }

    /// <summary>
    /// What bears on one attack: the attacker's and the target's conditions, the attack's tags, and each side's derived
    /// Channeling condition (SPRINT_3M M16), kept apart so its share is reported on its own (M18 (d)).
    /// </summary>
    private sealed record AttackConditions(
        IReadOnlyList<ActiveCondition> Attacker, IReadOnlyList<ActiveCondition> Target, IReadOnlyCollection<string> SourceTags,
        IReadOnlyList<ActiveCondition> AttackerChanneling, IReadOnlyList<ActiveCondition> TargetChanneling)
    {
        /// <summary>The attacker's derived always-on trait conditions (SPRINT_H2_1 T3), kept apart to be reported on their own.</summary>
        public IReadOnlyList<ActiveCondition> AttackerTraits { get; init; } = [];

        /// <summary>The target's derived always-on trait conditions.</summary>
        public IReadOnlyList<ActiveCondition> TargetTraits { get; init; } = [];
    }

    /// <summary>A share of an attack's damage and who to credit it to (the trait's name, or "traits").</summary>
    private readonly record struct DamageShares(int Amount, string? Name);

    /// <summary>
    /// Damage pipeline (DESIGN_SPIKE Decision 4). The slots exist so items, stats and crits can fill them in later without
    /// restructuring. Ley energy arrives as the derived Channeling condition (SPRINT_3M M16), through the same modifiers as
    /// conditions, but its share is worked out and reported on its own (M18 (d)).
    /// </summary>
    /// <returns>Roll is null for an attack that can't miss (<see cref="AttackKind.None"/>). MoveBonus is
    /// the part of the damage from <see cref="DamageSpec.BonusIfMoved"/>, before the multiplier.
    /// ConditionDamage is how much conditions changed the damage, signed (SPRINT_3B4 C4); ChannelingDamage how much
    /// Channeling did (the attacker's damage dealt and the target's damage taken). AmbushDamage is the extra damage for
    /// attacking from hiding (SPRINT_H2_1 T8), times the multiplier.</returns>
    private static (bool Hit, int Damage, bool IsCrit, AttackRoll? Roll, int MoveBonus, int ConditionDamage, int ChannelingDamage, DamageShares Traits, int AmbushDamage) ComputeAttack(
        CombatantState attacker, CombatantState target, AttackKind kind, DamageSpec spec, int accuracyBonus,
        IDiceRoller dice, AttackConditions conditions, bool rollDamage = true, int cellsMoved = 0, int reactionDodge = 0,
        int heightAccuracy = 0, int ambushAccuracy = 0, int ambushDamage = 0, TargetDefence? defence = null)
    {
        AttackRoll? roll = null;
        if (kind != AttackKind.None)
        {
            int conditionAccuracy = ConditionMath.AccuracyBonus(conditions.Attacker, kind);
            int channelingAccuracy = ConditionMath.AccuracyBonus(conditions.AttackerChanneling, kind);
            int conditionDodge = ConditionMath.DodgeBonus(conditions.Target, kind);
            int channelingDodge = ConditionMath.DodgeBonus(conditions.TargetChanneling, kind);
            int traitAccuracy = ConditionMath.AccuracyBonus(conditions.AttackerTraits, kind);
            int traitDodge = ConditionMath.DodgeBonus(conditions.TargetTraits, kind);
            // Someone who can't defend gets nothing from Dodge bonuses either (SPRINT_STAMINA_PROTOTYPE T6).
            if (defence is { CanDefend: false }) conditionDodge = channelingDodge = traitDodge = reactionDodge = 0;
            int dodgeBonus = conditionDodge + channelingDodge + traitDodge + reactionDodge;
            int accuracy = (kind == AttackKind.Melee ? attacker.Profile.MeleeAccuracy : attacker.Profile.RangedAccuracy)
                + accuracyBonus + conditionAccuracy + channelingAccuracy + traitAccuracy + heightAccuracy + ambushAccuracy;
            roll = new AttackRoll(dice.RollD20(), accuracy,
                defence?.Against(dodgeBonus) ?? target.Profile.Dodge + dodgeBonus)
            {
                TraitAccuracy = traitAccuracy,
                TraitDodge = traitDodge,
                TraitAccuracyName = traitAccuracy == 0 ? null
                    : Traits.Label(conditions.AttackerTraits.Where(c => ConditionMath.AccuracyBonus([c], kind) != 0)),
                TraitDodgeName = traitDodge == 0 ? null
                    : Traits.Label(conditions.TargetTraits.Where(c => ConditionMath.DodgeBonus([c], kind) != 0)),
                ConditionAccuracy = conditionAccuracy,
                ConditionDodge = conditionDodge,
                ReactionDodge = reactionDodge,
                ChannelingAccuracy = channelingAccuracy,
                ChannelingDodge = channelingDodge,
                HeightAccuracy = heightAccuracy,
                AmbushAccuracy = ambushAccuracy,
            };
            // A blocked blow does damage too, so it carries on to the damage roll (Hit is worked out again at the end).
            if (roll.Total < roll.TargetDodge && defence?.Blocks(roll) != true)
                return (false, 0, false, roll, 0, 0, 0, default, 0);
        }
        if (!rollDamage)
            return (true, 0, false, roll, 0, 0, 0, default, 0); // a finishing blow: the hit is what counts, conditions don't matter

        int baseDamage = dice.Roll((spec.Die ?? attacker.Profile.BaseDamage).Sides);
        int statModifier = 0;                                // stats (deferred)
        int weaponBonus = 0;                                 // items (4.2)
        int moveBonus = spec.BonusIfMoved is { } ifMoved && cellsMoved >= ifMoved.MinCells ? ifMoved.Bonus : 0;
        int abilityModifier = spec.Bonus + moveBonus;        // abilities (3B.3), incl. Charge's bonus
        int conditionModifier = ConditionMath.DamageDealtBonus(conditions.Attacker, kind);            // attacker's conditions (3B.4)
        int channelingModifier = ConditionMath.DamageDealtBonus(conditions.AttackerChanneling, kind); // attacker Channeling (3M.5)
        int traitModifier = ConditionMath.DamageDealtBonus(conditions.AttackerTraits, kind);           // attacker's traits (H2.1)
        int ambushModifier = ambushDamage;                                                            // from hiding (H2.1 T8)
        int totalDamage = (baseDamage + statModifier + weaponBonus + abilityModifier + conditionModifier + channelingModifier
                           + traitModifier + ambushModifier) * spec.Multiplier;

        bool isCrit = false;                                 // crit system (3B+)
        if (isCrit) totalDamage *= 2;

        // The target's damage taken (3B.4): flat, then percent, rounded down, never below 0. Worked out with and without
        // the target's Channeling so each share can be reported.
        // Then with the target's traits too (SPRINT_H2_1 T4), so their share is reported on its own as well.
        int beforeConditions = totalDamage - (conditionModifier + channelingModifier + traitModifier) * spec.Multiplier;
        int dealt = Math.Max(0, totalDamage);
        int takenByConditions = ConditionMath.ApplyDamageTaken(dealt, conditions.Target, conditions.SourceTags);
        int takenWithChanneling = conditions.TargetChanneling.Count == 0
            ? takenByConditions
            : ConditionMath.ApplyDamageTaken(dealt, [.. conditions.Target, .. conditions.TargetChanneling], conditions.SourceTags);
        int final = conditions.TargetTraits.Count == 0
            ? takenWithChanneling
            : ConditionMath.ApplyDamageTaken(dealt, [.. conditions.Target, .. conditions.TargetChanneling, .. conditions.TargetTraits],
                conditions.SourceTags);
        int channelingDamage = channelingModifier * spec.Multiplier + (takenWithChanneling - takenByConditions);
        int traitDamage = traitModifier * spec.Multiplier + (final - takenWithChanneling);
        var traits = new DamageShares(traitDamage, traitDamage == 0 ? null : Traits.Label(
            conditions.AttackerTraits.Where(c => ConditionMath.DamageDealtBonus([c], kind) != 0)
                .Concat(conditions.TargetTraits.Where(c => c.Definition.Modifiers.DamageTaken is { } t && t.AppliesTo(conditions.SourceTags)))));

        return (roll is null || roll.Total >= roll.TargetDodge, final, isCrit, roll, moveBonus, final - beforeConditions - channelingDamage - traitDamage, channelingDamage, traits,
            ambushModifier * spec.Multiplier);
    }

    // ----- Stamina rules mode (docs/roadmap/SPRINT_STAMINA_PROTOTYPE.md) -----

    /// <summary>How a target meets one attack (T6).</summary>
    private sealed record TargetDefence(StaminaRules Rules, StaminaProfile Profile, bool CanDefend, bool Winded)
    {
        /// <summary>The number a clean hit needs. Never under the base, whatever lowers it.</summary>
        public int Against(int dodgeBonus) =>
            CanDefend ? Math.Max(Rules.BaseDefence, Profile.Defence + dodgeBonus) : Rules.BaseDefence;

        /// <summary>The defence stopped it: over the base, short of a clean hit.</summary>
        public bool Defends(AttackRoll roll) => roll.Total >= Rules.BaseDefence && roll.Total < roll.TargetDodge;

        public bool Blocks(AttackRoll roll) => Profile.Kind == DefenceKind.Block && Defends(roll);
    }

    private readonly record struct StaminaResult(DefenceResult Defended, int StaminaDamage, int WindedDamage, int Absorbed);

    /// <summary>The target's defence against this attack, or null outside the stamina rules (its plain Dodge counts).</summary>
    private static TargetDefence? DefenceOf(RoundContext round, string targetId, AttackKind kind, AbilityDefinition? ability)
    {
        if (round.StaminaProfileOf(targetId) is not { } profile) return null;
        var conditions = round.Conditions[targetId];
        bool winded = round.IsWinded(targetId);
        bool works = profile.Kind == DefenceKind.Dodge
            ? !ConditionMath.IsBlocked(conditions, BlockKind.Move) // a Rooted combatant can't get out of the way
            : !StaminaMath.IsSpell(ability) && (kind == AttackKind.Melee || profile.BlocksRanged);
        return new TargetDefence(round.Config.Stamina!, profile,
            works && !winded && !ConditionMath.IsBlocked(conditions, BlockKind.All), winded);
    }

    /// <summary>What a rolled attack does to the target's stamina, and to its damage through armour, a block or being Winded (T7).</summary>
    private static (int Damage, StaminaResult Result) ResolveDefence(
        RoundContext round, string targetId, TargetDefence defence, AttackRoll roll, bool hit, int damage, int impact, bool spell)
    {
        var target = defence.Profile;
        if (!hit && !defence.Defends(roll)) return (0, default); // missed by itself
        if (!hit && target.Kind == DefenceKind.Dodge)
        {
            round.SpendStamina(targetId, target.DodgeCost);
            return (0, new StaminaResult(DefenceResult.Dodged, target.DodgeCost, 0, 0));
        }

        int winded = hit && defence.Winded ? defence.Rules.WindedDamage : 0;
        int raw = damage + winded;
        int final = Math.Max(0, raw - (spell ? 0 : target.Armour) - (hit ? 0 : target.BlockValue));
        // Armour never stops a clean hit completely; something that already took no damage (a ward) still takes none.
        if (hit && raw > 0) final = Math.Max(1, final);
        int lost = spell ? 0 : Math.Max(hit ? 0 : 1, impact - target.Poise);
        round.SpendStamina(targetId, lost, struck: true);
        return (final, new StaminaResult(hit ? DefenceResult.None : DefenceResult.Blocked, lost, winded, raw - final));
    }

    /// <summary>
    /// Charges every action going ahead this tick (T3), and notes the AP that went on moving and attacking (T4). A swing at
    /// nobody costs as much as one that lands.
    /// </summary>
    private static void SpendOnActions(RoundContext round, int tick)
    {
        if (round.Config.Stamina is not { } rules) return;
        foreach (var (id, queue) in round.Plans)
        {
            if (!round.Acts(id) || ActionAt(queue, tick) is not { } action) continue;
            if (action.Type == ActionType.Ability && !round.TickAbilities.ContainsKey(id)
                && !round.TickWatching.Any(w => w.CombatantId == id)) continue; // refused
            var profile = round.Combatants[id].Profile;
            round.SpendStamina(id, StaminaMath.Cost(action, profile, rules));
            if (StaminaMath.IsEffort(action, profile))
                round.EffortAp[id] = round.EffortAp.GetValueOrDefault(id) + round.Config.ApCost(action, profile);
        }
    }

    /// <summary>
    /// Hold Fast (E1): its user gets stamina back before the tick's movement and attacks, so one that was Winded can defend
    /// in this very tick, and can't be Staggered for the rest of the round.
    /// </summary>
    private static void ResolveStaminaRestores(RoundContext round)
    {
        foreach (var (id, active) in round.TickAbilities)
        {
            if (round.StaminaProfileOf(id) is not { } profile
                || active.Ability.Effects.OfType<RestoreStaminaEffect>().FirstOrDefault() is not { } restore) continue;
            int before = round.Stamina[id];
            round.Stamina[id] = Math.Min(profile.Max, before + restore.Amount);
            round.SteadyRounds[id] = Math.Max(1, round.SteadyRounds[id]);
            round.TickUses[active.UseIndex] = round.TickUses[active.UseIndex] with { StaminaRestored = round.Stamina[id] - before };
        }
    }

    private static List<StaminaChange> StaminaChanges(RoundContext round, Dictionary<string, int> before)
    {
        var changes = round.State.Combatants
            .Where(c => round.Stamina.TryGetValue(c.Id, out var now) && now != before[c.Id])
            .Select(c => new StaminaChange(c.Id, before[c.Id], round.Stamina[c.Id],
                Winded: before[c.Id] > 0 && round.IsWinded(c.Id) && !round.IsOut(c.Id),
                Staggered: round.TickStaggered.Contains(c.Id) && !round.IsOut(c.Id)))
            .ToList();
        round.TickStaggered.Clear();
        return changes;
    }

    /// <summary>
    /// End of round (T4): everyone still on their feet since it started gets some stamina back, plus more for each AP they
    /// didn't put into moving or attacking (unspent, spent on something else, or lost to being Winded or Staggered).
    /// </summary>
    private static List<StaminaRecovered> ResolveStaminaRecovery(RoundContext round)
    {
        var recovered = new List<StaminaRecovered>();
        if (round.Config.Stamina is not { } rules) return recovered;
        foreach (var c in round.State.Combatants)
        {
            if (!round.CanAct(c.Id) || round.StaminaProfileOf(c.Id) is not { } profile) continue;
            int rested = Math.Max(0, round.MaxAp[c.Id] - round.EffortAp.GetValueOrDefault(c.Id));
            int before = round.Stamina[c.Id];
            int after = Math.Min(profile.Max, before + rules.Recovery + rules.RecoveryPerAp * rested);
            if (after == before) continue;
            round.Stamina[c.Id] = after;
            recovered.Add(new StaminaRecovered(c.Id, after - before, after));
        }
        return recovered;
    }

    // ----- Phase 3: Effects -----

    private static List<EffectOutcome> ResolveEffectsPhase(RoundContext round, int tick)
    {
        var results = new List<EffectOutcome>();
        round.TickCallOuts.Clear();
        foreach (var (combatantId, queue) in round.Plans)
        {
            // Includes combatants who fell in this tick's attack phase.
            if (!round.Acts(combatantId)) continue;
            var action = ActionAt(queue, tick);
            switch (action?.Type)
            {
                case ActionType.Defend when round.Config.Stamina is null:
                    // Its effect, Guarded, was applied at the start of the tick (ResolveGuards).
                    results.Add(new EffectOutcome(combatantId, EffectType.Defend));
                    break;
                case ActionType.Stabilize:
                    results.Add(ResolveStabilize(round, combatantId, action.TargetCombatantId ?? ""));
                    break;
                case ActionType.Ability when round.TickAbilities.TryGetValue(combatantId, out var active):
                    ResolveAbilityConditions(round, combatantId, active);
                    if (active.Ability.Effects.OfType<HideEffect>().Any())
                        ResolveHide(round, combatantId, active);
                    break;
                case ActionType.CallOut:
                    round.TickCallOuts.Add(ResolveCallOut(round, combatantId));
                    break;
            }
        }
        return results;
    }

    /// <summary>
    /// Escapes (SPRINT_H2_2 E4), after the tick's other effects, so they're simultaneous with them: whoever is still up and
    /// stands on the map's edge leaves the battle. From the next tick on nothing finds them. One dropped by this tick's
    /// attacks doesn't get away.
    /// </summary>
    private static List<EscapeOutcome> ResolveEscapes(RoundContext round, int tick)
    {
        var results = new List<EscapeOutcome>();
        foreach (var (id, queue) in round.Plans)
        {
            if (ActionAt(queue, tick)?.Type != ActionType.Escape || round.TickStunned.Contains(id)) continue;
            if (!round.CanAct(id))
            {
                bool fellThisTick = round.IsOut(id) && round.TickStartStatus.GetValueOrDefault(id) == CombatantStatus.Standing;
                if (fellThisTick) results.Add(new EscapeOutcome(id, WastedReason.Fell));
            }
            else if (!round.Positions.TryGetValue(id, out var at) || !round.State.Map.IsEdge(at))
                results.Add(new EscapeOutcome(id, WastedReason.NotOnEdge));
            else
            {
                round.Escape(id);
                results.Add(new EscapeOutcome(id));
            }
        }
        return results;
    }

    /// <summary>
    /// Call Out (3C.2, SPRINT_3C S2): every enemy the caller sees at this tick's Attack-phase moment, from where everyone
    /// stands after the tick's movement (<see cref="Vision.Sees"/>, with the caller's standing sight: it acts in this tick
    /// even if an attack dropped it, like every other action). Statuses are taken from before the tick's attacks, as at that
    /// moment. Dead enemies aren't reported. It changes nothing in the fight: the Api turns it into intel for the allies.
    /// </summary>
    private static CallOutOutcome ResolveCallOut(RoundContext round, string callerId)
    {
        var caller = round.Combatants[callerId];
        var reported = new List<ReportedEnemy>();
        if (round.Positions.TryGetValue(callerId, out var from))
        {
            int range = ConditionMath.EffectiveVisionRange(caller.Profile, round.Conditions[callerId]);
            foreach (var enemy in round.Combatants.Values)
            {
                if (Relations.Between(caller, enemy) != Relation.Enemy || round.Hidden.Contains(enemy.Id)) continue; // H1
                var status = round.TickStartStatus.GetValueOrDefault(enemy.Id, round.Status[enemy.Id]);
                if (status == CombatantStatus.Dead || !round.Positions.TryGetValue(enemy.Id, out var at)) continue;
                if (Vision.Sees(round.State.Map, from, range, at)) reported.Add(new ReportedEnemy(enemy.Id, at, status));
            }
        }
        return new CallOutOutcome(callerId, reported);
    }

    /// <summary>
    /// An ability's <see cref="ApplyConditionEffect"/>s (SPRINT_3B4 C2), in effect order, each on the targets
    /// the ability found in the Attack phase, in that order. A target must still be standing and in range (or
    /// be the caster), and for a condition that needs a hit, the same activation must have hit it.
    /// </summary>
    private static void ResolveAbilityConditions(RoundContext round, string casterId, ActiveAbility active)
    {
        var ability = active.Ability;
        var targets = round.TickTargets.GetValueOrDefault(casterId) ?? [];
        var hits = round.TickHits.GetValueOrDefault(casterId);
        foreach (var effect in EffectsOf(ability, round.TickChanneled.Contains(casterId)).OfType<ApplyConditionEffect>())
        {
            // In the stamina mode some abilities hit stamina instead (Shield Bash, SPRINT_STAMINA_PROTOTYPE T3).
            if (round.Config.Stamina is not null && ability.Stamina?.Skips(effect.Condition.Id) == true) continue;
            foreach (var targetId in targets)
            {
                // An attack an Intercept took (3B.6 PR 3): its condition follows it, with the range waived like the attack's.
                bool intercepted = round.TickRedirects.GetValueOrDefault(casterId) == targetId;
                var wasted = CheckConditionTarget(round, casterId, targetId, ability.Targeting, waiveRange: intercepted);
                if (wasted == WastedReason.None && effect.RequiresHit && hits?.Contains(targetId) != true)
                    wasted = WastedReason.Missed;
                if (wasted != WastedReason.None)
                    round.TickConditions.Add(new ConditionOutcome(
                        casterId, targetId, effect.Condition.Id, ability.Id, ConditionResultKind.Wasted, 0, wasted));
                else if (Resists(round, casterId, targetId, effect.Condition))
                    round.TickConditions.Add(new ConditionOutcome(
                        casterId, targetId, effect.Condition.Id, ability.Id, ConditionResultKind.Resisted, 0));
                else
                    round.TickConditions.Add(round.ApplyCondition(casterId, targetId, effect.Condition, effect.Duration, ability.Id));
                // Putting a condition on an enemy from hiding reveals the caster (SPRINT_3C H4); buffing allies doesn't.
                if (wasted == WastedReason.None && Relations.Between(round.Combatants[casterId], round.Combatants[targetId]) == Relation.Enemy)
                    round.Reveal(casterId, 0);
            }
        }
    }

    /// <summary>
    /// ConditionResist (SPRINT_3B4 C9): a harmful condition from an enemy is resisted when the target's d100
    /// comes up at or under its <see cref="CombatProfile.ConditionResist"/>. The d100 is only rolled when that
    /// is above 0, so combatants without resistance never change the dice sequence; beneficial conditions and
    /// conditions from allies or yourself are never rolled against.
    /// </summary>
    private static bool Resists(RoundContext round, string casterId, string targetId, ConditionDefinition condition)
    {
        var target = round.Combatants[targetId];
        int resist = target.Profile.ConditionResist;
        if (!condition.Harmful || resist <= 0) return false;
        if (Relations.Between(round.Combatants[casterId], target) != Relation.Enemy) return false;
        return round.Dice.Roll(100) <= resist;
    }

    /// <summary>
    /// Whether a condition can land on a target right now (the condition side of <see cref="CheckAttackTarget"/>):
    /// the target exists → it's on the side the targeting allows → it's standing (conditions never go on
    /// someone who is down, SPRINT_3B4 C10) → it's within range of the caster and in its line of sight (the caster
    /// itself always is).
    /// </summary>
    private static WastedReason CheckConditionTarget(
        RoundContext round, string casterId, string targetId, Targeting targeting, bool waiveRange = false)
    {
        if (!round.Combatants.TryGetValue(targetId, out var target))
            return WastedReason.InvalidTarget;
        if (casterId == targetId)
            return round.IsOut(targetId) ? WastedReason.TargetDefeated : WastedReason.None;
        if (!Relations.Matches(round.Combatants[casterId], target, targeting))
            return WastedReason.InvalidTargetType;
        if (round.Status[targetId] == CombatantStatus.Escaped)
            return WastedReason.TargetEscaped;
        if (round.IsOut(targetId))
            return WastedReason.TargetDefeated;
        if (round.HiddenFrom(casterId, targetId))
            return WastedReason.TargetHidden;
        if (!waiveRange && !round.WithinRange(casterId, targetId, targeting.Range))
            return WastedReason.OutOfRange;
        if (!waiveRange && !round.CanSee(casterId, targetId))
            return WastedReason.NoLineOfSight;
        return WastedReason.None;
    }

    /// <summary>
    /// Hide (3C.3, SPRINT_3C H2), in the Effects phase: the caster becomes Hidden unless a standing enemy sees it now (the
    /// first in combatant order is reported), from where everyone stands after the tick's movement. A caster that fell this
    /// tick doesn't hide. Its cooldown has started either way.
    /// </summary>
    private static void ResolveHide(RoundContext round, string casterId, ActiveAbility active)
    {
        if (round.IsOut(casterId) || !round.Positions.TryGetValue(casterId, out var at))
        {
            round.TickUses[active.UseIndex] = round.TickUses[active.UseIndex] with { WastedReason = WastedReason.TargetDefeated };
            return;
        }
        var caster = round.Combatants[casterId];
        var seenBy = round.State.Combatants.FirstOrDefault(e =>
            Relations.Between(caster, e) == Relation.Enemy && round.SeesCell(e.Id, at))?.Id;
        if (seenBy is not null)
            round.TickUses[active.UseIndex] = round.TickUses[active.UseIndex] with { WastedReason = WastedReason.Seen };
        else
            round.Hidden.Add(casterId);
        round.TickHides.Add(new HideOutcome(casterId, active.Ability.Id, seenBy));
    }

    /// <summary>
    /// Spotting (3C.3, SPRINT_3C H3), at the end of each tick after the Effects phase: each Hidden combatant (combatant order)
    /// is checked by the standing enemies that see its cell (<see cref="Vision.Sees"/>). If one of them is adjacent, the
    /// first such (combatant order) spots it automatically, with no dice. Otherwise each of them in combatant order rolls
    /// d20 + <see cref="CombatProfile.Perception"/> against <see cref="RulesConfig.SpotDifficulty"/> until one succeeds. Dice
    /// are rolled only when there is a Hidden combatant and a candidate spotter that isn't adjacent, so rounds with nobody
    /// hidden keep their dice sequence. Spotted means spotted by the whole side: Hidden is cleared.
    /// </summary>
    private static void ResolveSpotting(RoundContext round)
    {
        if (round.Hidden.Count == 0) return;
        foreach (var hidden in round.State.Combatants)
        {
            if (!round.Hidden.Contains(hidden.Id) || !round.Positions.TryGetValue(hidden.Id, out var at)) continue;
            var spotters = round.State.Combatants
                .Where(e => Relations.Between(hidden, e) == Relation.Enemy && round.SeesCell(e.Id, at))
                .ToList();
            if (spotters.Count == 0) continue;
            if (spotters.FirstOrDefault(e => round.Positions[e.Id].ChebyshevDistanceTo(at) <= 1) is { } adjacent)
            {
                round.TickSpotChecks.Add(new SpotOutcome(hidden.Id, adjacent.Id, Automatic: true, Success: true));
                round.Hidden.Remove(hidden.Id);
                continue;
            }
            foreach (var spotter in spotters)
            {
                int d20 = round.Dice.RollD20();
                int perception = spotter.Profile.Perception;
                bool success = d20 + perception >= RulesConfig.SpotDifficulty;
                round.TickSpotChecks.Add(new SpotOutcome(hidden.Id, spotter.Id, Automatic: false, success, d20, perception));
                if (!success) continue;
                round.Hidden.Remove(hidden.Id);
                break;
            }
        }
    }

    /// <summary>
    /// Stabilize (3B.5): an adjacent Downed target stops bleeding out and becomes Stable. Runs in
    /// plan order, so of two stabilizers on one target the second finds it already Stable.
    /// </summary>
    private static EffectOutcome ResolveStabilize(RoundContext round, string stabilizerId, string targetId)
    {
        var wasted = WastedReason.None;
        if (!round.Combatants.ContainsKey(targetId))
            wasted = WastedReason.InvalidTarget;
        else if (round.Status[targetId] == CombatantStatus.Escaped)
            wasted = WastedReason.TargetEscaped;
        else if (round.Status[targetId] != CombatantStatus.Downed)
            wasted = WastedReason.TargetNotDowned;
        else if (!round.InMeleeReach(stabilizerId, targetId))
            wasted = WastedReason.OutOfMeleeReach;
        else if (!round.CanSee(stabilizerId, targetId))
            wasted = WastedReason.NoLineOfSight;

        if (wasted == WastedReason.None)
        {
            round.SetStatus(targetId, CombatantStatus.Stable);
            round.Bleedout[targetId] = 0;
        }
        return new EffectOutcome(stabilizerId, EffectType.Stabilize, targetId, wasted);
    }

    // ----- End of round -----

    /// <summary>
    /// Periodic effects at the start of the end of round (SPRINT_3B4 C11): every standing combatant rolls its
    /// conditions' periodic damage and healing, in combatant order, then the order the conditions were applied
    /// (damage dice go into the dice sequence here). Damage goes through the bearer's own damage-taken
    /// modifiers with the condition's tags. Everything is netted per combatant as one batch, capped at MaxHp,
    /// then the same 0-HP check as a tick runs: whoever falls here fell this round, so their bleedout doesn't
    /// count down yet, and falling clears their conditions.
    /// </summary>
    private static List<PeriodicOutcome> ResolvePeriodic(RoundContext round)
    {
        var rolled = new List<(string CombatantId, ActiveCondition Condition, PeriodicEffect Effect, int Amount, int ConditionDamage)>();
        var deltas = new Dictionary<string, int>();
        foreach (var c in round.State.Combatants)
        {
            if (round.IsOut(c.Id)) continue;
            // Channeling where it stands now counts too (an affinity with a periodic effect, LEY_LINES.md §6).
            var channeling = round.ChannelingFor(c.Id, null);
            var conditions = channeling.Count == 0 ? round.Conditions[c.Id] : [.. round.Conditions[c.Id], .. channeling];
            // Always-on traits change the damage taken too (Last Stand, SPRINT_H2_1 T3); they have no periodic effects.
            var traits = round.TraitsFor(c.Id);
            var takenBy = traits.Count == 0 ? conditions : [.. conditions, .. traits];
            foreach (var condition in conditions)
            {
                if (condition.Definition.Modifiers.Periodic is not { } effect) continue;
                int raw = Math.Max(0, (effect.Die is { } die ? round.Dice.Roll(die.Sides) : 0) + effect.Bonus);
                int amount = raw, conditionDamage = 0;
                if (effect.Kind == PeriodicKind.Damage)
                {
                    amount = ConditionMath.ApplyDamageTaken(raw, takenBy, condition.Definition.Tags);
                    conditionDamage = amount - raw;
                }
                rolled.Add((c.Id, condition, effect, amount, conditionDamage));
                deltas[c.Id] = deltas.GetValueOrDefault(c.Id) + (effect.Kind == PeriodicKind.Heal ? amount : -amount);
            }
        }
        if (rolled.Count == 0) return [];

        var hpBefore = new Dictionary<string, int>(round.Hp);
        foreach (var (id, delta) in deltas)
            round.Hp[id] = Math.Min(round.Hp[id] + delta, round.Combatants[id].MaxHp);

        var fell = new HashSet<string>();
        ResolveFalls(round, fell);

        return rolled.Select(r => new PeriodicOutcome(
            r.CombatantId,
            r.Condition.Id,
            r.Effect.Kind,
            r.Amount,
            HpBefore: hpBefore[r.CombatantId],
            HpAfter: round.Hp[r.CombatantId],
            Status: round.Status[r.CombatantId],
            Fell: fell.Contains(r.CombatantId),
            ConditionDamage: r.ConditionDamage)
        {
            SourceId = r.Condition.SourceId,
        }).ToList();
    }

    /// <summary>
    /// Bleedout countdown (3B.5): everyone who was Downed when the round started and still is
    /// loses a round; at 0 they die. The round a combatant falls in doesn't count.
    /// </summary>
    private static List<BleedoutOutcome> ResolveBleedout(RoundContext round)
    {
        var results = new List<BleedoutOutcome>();
        foreach (var c in round.State.Combatants)
        {
            if (!round.DownedAtStart.Contains(c.Id) || round.Status[c.Id] != CombatantStatus.Downed) continue;
            int left = Math.Max(0, round.Bleedout[c.Id] - 1);
            round.Bleedout[c.Id] = left;
            if (left == 0) round.SetStatus(c.Id, CombatantStatus.Dead);
            results.Add(new BleedoutOutcome(c.Id, left, left == 0));
        }
        return results;
    }

    /// <summary>
    /// Cooldowns for the next round (ABILITIES.md A10): every existing cooldown goes down by one
    /// (and is dropped at 0), then each ability used this round is set to its full cooldown. Used in
    /// round 3 with cooldown 2: not plannable in rounds 4 and 5, ready again in round 6. Channeling may have cut that
    /// (SPRINT_3M M17): never below 1.
    /// </summary>
    private static Dictionary<string, IReadOnlyDictionary<string, int>> ResolveCooldowns(RoundContext round)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, int>>();
        foreach (var c in round.State.Combatants)
        {
            var next = new Dictionary<string, int>();
            foreach (var (abilityId, left) in c.Cooldowns)
                if (left > 1) next[abilityId] = left - 1;
            if (round.UsedAbilities.TryGetValue(c.Id, out var used))
                foreach (var abilityId in used)
                    if (c.Profile.FindAbility(abilityId) is { Cooldown: > 0 } ability)
                        next[abilityId] = Math.Max(1, ability.Cooldown - round.CooldownCuts.GetValueOrDefault((c.Id, abilityId)));
            result[c.Id] = next.Count == 0 && c.Cooldowns.Count == 0 ? c.Cooldowns : next;
        }
        return result;
    }

    /// <summary>
    /// Conditions for the next round (SPRINT_3B4 C5): one with no rounds left is removed, any other goes down
    /// by one. Runs last, after bleedout and cooldowns.
    /// </summary>
    private static (Dictionary<string, IReadOnlyList<ActiveCondition>>, List<ExpiredCondition>) ResolveConditionCountdown(RoundContext round)
    {
        var next = new Dictionary<string, IReadOnlyList<ActiveCondition>>();
        var expired = new List<ExpiredCondition>();
        foreach (var c in round.State.Combatants)
        {
            var current = round.Conditions[c.Id];
            if (current.Count == 0)
            {
                next[c.Id] = current;
                continue;
            }
            next[c.Id] = ConditionMath.CountDown(current, out var gone);
            expired.AddRange(gone.Select(id => new ExpiredCondition(c.Id, id)));
        }
        return (next, expired);
    }

    // ----- Helpers -----

    /// <summary>
    /// The part of <paramref name="path"/> a move may legally walk (SPRINT_3M M20): it stops before a step that costs
    /// more than the <paramref name="points"/> left, and never goes onto a cell that blocks movement or off the map.
    /// Also returns each step's cost (terrain plus a body's extra, <see cref="Pathfinder.StepCost"/>), for the budget.
    /// </summary>
    private static (List<GridPosition> Path, int[] StepCosts) LegalPrefix(
        List<GridPosition> path, BattleMap map, PathObstacles obstacles, int points)
    {
        var costs = new List<int>();
        int length = 1; // the start cell
        while (length < path.Count && map.IsPassable(path[length]))
        {
            int cost = Pathfinder.StepCost(map, path[length - 1], path[length], obstacles);
            if (cost > points) break;
            points -= cost;
            costs.Add(cost);
            length++;
        }
        return (length == path.Count ? path : path.GetRange(0, length), costs.ToArray());
    }

    /// <summary>An ability's effects this tick: its own, then its channeled ones if they triggered (SPRINT_3M M18).</summary>
    private static IReadOnlyList<AbilityEffect> EffectsOf(AbilityDefinition ability, bool channeled) =>
        channeled && ability.Channeled is { } block ? [.. ability.Effects, .. block.Effects] : ability.Effects;

    /// <summary>
    /// Whether an ability's <see cref="AbilityDefinition.Channeled"/> effects trigger (SPRINT_3M M18): its caster is
    /// Channeling a cell (standing on it; affinities don't matter) with a power for this ability of at least the block's
    /// minimum, and the block's aspect, if any, is in the cell.
    /// </summary>
    private static bool ChanneledTriggers(RoundContext round, string casterId, AbilityDefinition ability)
    {
        if (ability.Channeled is not { } block || round.ChannelingCell(casterId) is not { } cell) return false;
        if (block.Aspect is { } aspect && cell.AspectPower(aspect) is null) return false;
        return Channeling.PowerFor(cell, ability, round.Combatants[casterId].Profile) >= block.MinPower;
    }

    private static PlannedAction? ActionAt(IReadOnlyList<PlannedAction> queue, int tick) =>
        tick < queue.Count ? queue[tick] : null; // exhausted queue → idle

    /// <summary>An ability going ahead this tick: its definition, the queued action, and its entry in <see cref="RoundContext.TickUses"/>.</summary>
    private sealed record ActiveAbility(AbilityDefinition Ability, PlannedAction Action, int UseIndex);

    private sealed class Mover(string combatantId, List<GridPosition> fullPath, int[] stepCosts, int speed)
    {
        public string CombatantId { get; } = combatantId;
        public List<GridPosition> FullPath { get; } = fullPath;
        /// <summary>Movement points each step of <see cref="FullPath"/> costs (step i goes from cell i to cell i + 1).</summary>
        public int[] StepCosts { get; } = stepCosts;
        public int Speed { get; } = speed;
        /// <summary>The ability moving this combatant (Dash, Charge), or null for a plain move.</summary>
        public string? AbilityId { get; init; }
        /// <summary>Steps taken count toward the round's shared movement budget.</summary>
        public bool UsesBudget { get; init; } = true;
        /// <summary>Provokes no passive opportunity attacks (Disengage, SPRINT_3B6 X4).</summary>
        public bool Disengaging { get; init; }
        public int CurrentStep { get; set; }
        public bool Stopped { get; set; }
        /// <summary>A reaction dropped it mid-path (it also has <see cref="Stopped"/>).</summary>
        public bool Fell { get; set; }
        public string? BlockedBy { get; set; }
        /// <summary>Combatants walled the target off when the route was planned (SPRINT_3M M8): the first of them.</summary>
        public string? RouteBlockedBy { get; init; }
    }

    /// <summary>Private working copy of the round's mutable state; the caller's inputs are never touched.</summary>
    private sealed class RoundContext
    {
        public EncounterState State { get; }
        public IReadOnlyDictionary<string, IReadOnlyList<PlannedAction>> Plans { get; }
        public IDiceRoller Dice { get; }
        public RulesConfig Config { get; }
        public Dictionary<string, CombatantState> Combatants { get; }

        /// <summary>Occupied cells. Combatants with no map position are absent until they move.</summary>
        public Dictionary<string, GridPosition> Positions { get; }
        public Dictionary<string, int> Hp { get; }

        /// <summary>Movement points each combatant has spent this round (the shared movement budget, M20).</summary>
        public Dictionary<string, int> MovementSpent { get; } = [];

        /// <summary>Cells each caster's ability move covered in the current tick (Charge's bonus reads it).</summary>
        public Dictionary<string, int> AbilityCellsMoved { get; } = [];

        /// <summary>Everyone's status as the round goes (3B.5).</summary>
        public Dictionary<string, CombatantStatus> Status { get; }

        /// <summary>Bleedout rounds left, for Downed combatants.</summary>
        public Dictionary<string, int> Bleedout { get; }

        /// <summary>Downed when the round started: their bleedout counts down at its end.</summary>
        public HashSet<string> DownedAtStart { get; }

        /// <summary>Downed or Stable when the round started: the only ones a finishing blow can hit.</summary>
        public HashSet<string> OutAtStart { get; }

        public List<string> DefeatedThisRound { get; } = [];

        /// <summary>Abilities each combatant has used so far this round (they start cooldowns at its end).</summary>
        public Dictionary<string, HashSet<string>> UsedAbilities { get; } = [];

        /// <summary>The abilities going ahead in the current tick, by caster (set at the start of each tick).</summary>
        public Dictionary<string, ActiveAbility> TickAbilities { get; } = [];

        /// <summary>Every ability activation of the current tick, in plan order (auto targets are filled in during the attack phase).</summary>
        public List<AbilityUse> TickUses { get; } = [];

        /// <summary>Everyone's conditions as the round goes (3B.4).</summary>
        public Dictionary<string, IReadOnlyList<ActiveCondition>> Conditions { get; }

        /// <summary>Combatants a condition stops from acting in the current tick (Stunned, C8).</summary>
        public HashSet<string> TickStunned { get; } = [];

        /// <summary>Actions conditions stopped in the current tick, in order.</summary>
        public List<BlockedAction> TickBlocked { get; } = [];

        /// <summary>
        /// Each combatant's movement budget for the round: its profile's range changed by the conditions it had
        /// when the round started (C6). Conditions applied during the round don't change it.
        /// </summary>
        public Dictionary<string, int> MovementRange { get; }

        /// <summary>Reactions in the current tick, in resolution order (3B.6).</summary>
        public List<ReactionOutcome> TickReactions { get; } = [];

        /// <summary>
        /// Prepared reactions watching right now (SPRINT_3B6 X8, X16): watcher → its prepared ability. One entered at the
        /// start of its tick and leaves when it fires, the watcher falls or is Stunned, or the round ends.
        /// </summary>
        public Dictionary<string, AbilityDefinition> Watching { get; } = [];

        /// <summary>Prepared reactions that started watching in the current tick, in plan order.</summary>
        public List<PreparedReaction> TickWatching { get; } = [];

        /// <summary>Call Outs resolved in the current tick's Effects phase (3C.2).</summary>
        public List<CallOutOutcome> TickCallOuts { get; } = [];

        /// <summary>Hidden from their enemies right now (3C.3, SPRINT_3C H1). Standing combatants only.</summary>
        public HashSet<string> Hidden { get; }

        /// <summary>Hide attempts in the current tick's Effects phase (3C.3).</summary>
        public List<HideOutcome> TickHides { get; } = [];

        /// <summary>Hidden combatants that revealed themselves in the current tick, in order (3C.3).</summary>
        public List<RevealOutcome> TickRevealed { get; } = [];

        /// <summary>Spot checks at the end of the current tick (3C.3).</summary>
        public List<SpotOutcome> TickSpotChecks { get; } = [];

        /// <summary>Everyone's status before the current tick's Attack phase (what a Call Out reports, 3C.2).</summary>
        public Dictionary<string, CombatantStatus> TickStartStatus { get; } = [];

        /// <summary>Combatants who have made their one passive reaction this tick (SPRINT_3B6 X5).</summary>
        public HashSet<string> PassiveUsedThisTick { get; } = [];

        /// <summary>Conditions applied in the current tick, in order.</summary>
        public List<ConditionOutcome> TickConditions { get; } = [];

        /// <summary>The targets each ability found in the current tick's Attack phase, by caster.</summary>
        public Dictionary<string, IReadOnlyList<string>> TickTargets { get; } = [];

        /// <summary>Abilities whose attack an Intercept took in the current tick: caster → the interceptor (3B.6 PR 3).</summary>
        public Dictionary<string, string> TickRedirects { get; } = [];

        /// <summary>The targets each ability's attacks hit in the current tick, by caster (for conditions that need a hit).</summary>
        public Dictionary<string, HashSet<string>> TickHits { get; } = [];

        /// <summary>Casters whose ability's channeled effects triggered in the current tick (SPRINT_3M M18).</summary>
        public HashSet<string> TickChanneled { get; } = [];

        /// <summary>Rounds Channeling took off each (caster, ability)'s cooldown this round (SPRINT_3M M17).</summary>
        public Dictionary<(string CombatantId, string AbilityId), int> CooldownCuts { get; } = [];

        /// <summary>
        /// Standing when the round started and hasn't fallen since: the only ones whose queues still
        /// run. Someone healed back up mid-round stays off it until the next round.
        /// </summary>
        private HashSet<string> Acting { get; }

        // ----- Stamina rules mode (SPRINT_STAMINA_PROTOTYPE); all empty with it off -----

        /// <summary>Stamina now, for combatants under the stamina rules. Changes of a batch wait in the deltas until it settles.</summary>
        public Dictionary<string, int> Stamina { get; } = [];

        /// <summary>AP each combatant can spend this round, and how much of it went on moving and attacking (T4).</summary>
        public Dictionary<string, int> MaxAp { get; }
        public Dictionary<string, int> EffortAp { get; } = [];

        /// <summary>Rounds left, this one included, during which a combatant can't be Staggered.</summary>
        public Dictionary<string, int> SteadyRounds { get; } = [];

        /// <summary>Staggered and yet to lose an action for it this round.</summary>
        public HashSet<string> Staggered { get; } = [];

        /// <summary>Staggered during the current tick, for its report.</summary>
        public HashSet<string> TickStaggered { get; } = [];

        private readonly Dictionary<string, int> _staminaSpent = [];
        private readonly HashSet<string> _struck = [];

        /// <summary>The combatant's stamina values when the mode is on, else null.</summary>
        public StaminaProfile? StaminaProfileOf(string id) => Config.Stamina is null ? null : Combatants[id].Profile.Stamina;

        /// <summary>Out of stamina (T5): can't attack, react or defend. Read before a batch settles, so a batch is simultaneous.</summary>
        public bool IsWinded(string id) => Stamina.TryGetValue(id, out var left) && left <= 0;

        /// <summary>Adds a stamina cost to the current batch.</summary>
        /// <param name="struck">A blow took it, so running out this way Staggers.</param>
        public void SpendStamina(string id, int amount, bool struck = false)
        {
            if (amount <= 0 || !Stamina.ContainsKey(id)) return;
            _staminaSpent[id] = _staminaSpent.GetValueOrDefault(id) + amount;
            if (struck) _struck.Add(id);
        }

        /// <summary>Applies the batch's costs at once, down to the debt limit, and Staggers whoever a blow ran out of stamina (T4, T5).</summary>
        public void SettleStamina()
        {
            foreach (var (id, spent) in _staminaSpent)
            {
                int before = Stamina[id];
                Stamina[id] = Math.Max(-Config.Stamina!.DebtLimit, before - spent);
                if (before > 0 && Stamina[id] <= 0 && _struck.Contains(id) && !IsOut(id)
                    && SteadyRounds.GetValueOrDefault(id) == 0)
                {
                    SteadyRounds[id] = 2; // the rest of this round and the next one
                    Staggered.Add(id);
                    TickStaggered.Add(id);
                }
            }
            _staminaSpent.Clear();
            _struck.Clear();
        }

        public RoundContext(
            EncounterState state,
            IReadOnlyDictionary<string, IReadOnlyList<PlannedAction>> plans,
            IDiceRoller dice,
            RulesConfig config)
        {
            State = state;
            Dice = dice;
            Config = config;
            Combatants = state.Combatants.ToDictionary(c => c.Id);
            Positions = state.Combatants
                .Where(c => c.Position.HasValue)
                .ToDictionary(c => c.Id, c => c.Position!.Value);
            Hp = state.Combatants.ToDictionary(c => c.Id, c => c.Hp);
            Status = state.Combatants.ToDictionary(c => c.Id, c => c.Status);
            Bleedout = state.Combatants.ToDictionary(c => c.Id, c => c.BleedoutRoundsLeft);
            // Someone who is already down carries no conditions (SPRINT_3B4 C10), whatever the input says.
            Conditions = state.Combatants.ToDictionary(c => c.Id, c => c.IsDefeated ? [] : c.Conditions);
            // Budgets come from the conditions and Channeling at the start of the round (C6, SPRINT_3M M16).
            var budget = state.Combatants.ToDictionary(c => c.Id,
                c => Channeling.WithBudget(Conditions[c.Id], c.Profile, c.IsDefeated ? null : c.Position, state.Map));
            MovementRange = state.Combatants.ToDictionary(c => c.Id, c => ConditionMath.EffectiveMovementRange(c.Profile, budget[c.Id]));
            MaxAp = state.Combatants.ToDictionary(c => c.Id, c => ConditionMath.EffectiveMaxAp(c.Profile, budget[c.Id]));
            foreach (var c in state.Combatants)
                if (config.Stamina is not null && c.Profile.Stamina is { } tiring)
                {
                    Stamina[c.Id] = Math.Min(c.Stamina ?? tiring.Max, tiring.Max);
                    SteadyRounds[c.Id] = c.SteadyRounds;
                }
            DownedAtStart = state.Combatants.Where(c => c.Status == CombatantStatus.Downed).Select(c => c.Id).ToHashSet();
            OutAtStart = state.Combatants
                .Where(c => c.Status is CombatantStatus.Downed or CombatantStatus.Stable).Select(c => c.Id).ToHashSet();
            Acting = state.Combatants.Where(c => !c.IsDefeated).Select(c => c.Id).ToHashSet();
            Hidden = state.Combatants.Where(c => c.Hidden && !c.IsDefeated).Select(c => c.Id).ToHashSet();

            foreach (var id in plans.Keys)
                if (!Combatants.ContainsKey(id))
                    throw new ArgumentException($"Plan given for unknown combatant '{id}'.", nameof(plans));

            // Each queue is cut to the actions its combatant can afford (roadmap 3B.2), with the AP its
            // conditions left it at the start of the round (C6). PlanningService rejects over-budget plans,
            // so this only guards the engine.
            // A new insertion-ordered dictionary keeps plan order.
            var affordable = new Dictionary<string, IReadOnlyList<PlannedAction>>();
            foreach (var (id, queue) in plans)
            {
                int n = PlanValidator.AffordableCount(queue, ConditionMath.EffectiveProfile(Combatants[id].Profile, budget[id]), config);
                affordable[id] = n == queue.Count ? queue : queue.Take(n).ToList();
            }
            Plans = affordable;
        }

        /// <summary>Not standing (Downed, Stable, Dead or Escaped).</summary>
        public bool IsOut(string id) => Status[id] != CombatantStatus.Standing;

        /// <summary>
        /// The ley cell a combatant is Channeling right now (SPRINT_3M M16): standing on one. Read from the live positions,
        /// so it follows every movement step and the end of each tick's Movement phase.
        /// </summary>
        public LeyCell? ChannelingCell(string id) =>
            IsOut(id) || !Positions.TryGetValue(id, out var p) ? null : State.Map.LeyAt(p);

        /// <summary>The power Channeling gives this combatant's action right now (0 off a ley cell), for <paramref name="ability"/> (aspects).</summary>
        public int ActionPower(string id, AbilityDefinition? ability) =>
            ChannelingCell(id) is { } cell ? Channeling.PowerFor(cell, ability, Combatants[id].Profile) : 0;

        /// <summary>
        /// The derived Channeling condition on a combatant right now (empty off a ley cell or without affinities): at the
        /// power for <paramref name="ability"/> for its own action, or the cell's power (null) for defence.
        /// </summary>
        public IReadOnlyList<ActiveCondition> ChannelingFor(string id, AbilityDefinition? ability)
        {
            var affinities = Combatants[id].Profile.Affinities;
            return affinities.Count == 0 ? [] : Channeling.Conditions(affinities, ActionPower(id, ability));
        }

        /// <summary>The derived always-on trait conditions on a combatant right now (SPRINT_H2_1 T3), at its live HP.</summary>
        public IReadOnlyList<ActiveCondition> TraitsFor(string id) => Traits.Conditions(Combatants[id].Profile, Hp[id]);

        /// <summary>Its queued actions still run: standing since the start of the round.</summary>
        public bool CanAct(string id) => Acting.Contains(id);

        /// <summary>Its action at the current tick resolves: it can act and no condition stops it this tick (C8).</summary>
        public bool Acts(string id) => Acting.Contains(id) && !TickStunned.Contains(id);

        /// <summary>Changes a status, recording anyone who stops standing this round (their queue is void from then on).</summary>
        public void SetStatus(string id, CombatantStatus status)
        {
            if (Status[id] == CombatantStatus.Standing && status != CombatantStatus.Standing)
            {
                DefeatedThisRound.Add(id);
                Acting.Remove(id);
                Watching.Remove(id); // a watcher who falls stops watching (SPRINT_3B6 X8)
                Conditions[id] = []; // falling clears every condition (SPRINT_3B4 C10)
                Hidden.Remove(id); // and a body is in plain sight (SPRINT_3C H1)
            }
            Status[id] = status;
        }

        /// <summary>Takes a combatant off the map and out of the battle (SPRINT_H2_2 E4). Not a fall: it isn't among the defeated.</summary>
        public void Escape(string id)
        {
            Status[id] = CombatantStatus.Escaped;
            Positions.Remove(id);
            Acting.Remove(id);
            Watching.Remove(id);
            Conditions[id] = [];
            Hidden.Remove(id);
        }

        /// <summary>
        /// <paramref name="targetId"/> is Hidden and <paramref name="viewerId"/> is its enemy (SPRINT_3C H1): the viewer can't
        /// target it, find it as an auto target, react to it or route around it.
        /// </summary>
        public bool HiddenFrom(string viewerId, string targetId) =>
            Hidden.Contains(targetId)
            && Combatants.TryGetValue(viewerId, out var viewer)
            && Relations.Between(viewer, Combatants[targetId]) == Relation.Enemy;

        /// <summary>Clears a combatant's Hidden state because it gave itself away (SPRINT_3C H4), and reports it once.</summary>
        public void Reveal(string id, int step)
        {
            if (Hidden.Remove(id)) TickRevealed.Add(new RevealOutcome(id, step));
        }

        /// <summary>
        /// Whether <paramref name="viewerId"/> sees <paramref name="cell"/> right now (<see cref="Vision.Sees"/>): standing, on the
        /// map, with the vision its conditions give it.
        /// </summary>
        public bool SeesCell(string viewerId, GridPosition cell) =>
            !IsOut(viewerId)
            && Positions.TryGetValue(viewerId, out var from)
            && Vision.Sees(State.Map, from, ConditionMath.EffectiveVisionRange(Combatants[viewerId].Profile, Conditions[viewerId]), cell);

        /// <summary>
        /// Puts a condition on <paramref name="targetId"/> (or refreshes it, SPRINT_3B4 C12) and reports it.
        /// The caller has already checked the target can take it.
        /// </summary>
        public ConditionOutcome ApplyCondition(
            string sourceId, string targetId, ConditionDefinition condition, int duration, string? abilityId)
        {
            var updated = ConditionMath.Apply(Conditions[targetId], new ActiveCondition(condition, duration, sourceId), out bool refreshed);
            Conditions[targetId] = updated;
            int left = updated.First(c => c.Id == condition.Id).RoundsLeft;
            return new ConditionOutcome(sourceId, targetId, condition.Id, abilityId,
                refreshed ? ConditionResultKind.Refreshed : ConditionResultKind.Applied, left);
        }

        /// <summary>
        /// Both combatants are on the map and within melee reach. A combatant with no map
        /// position isn't on the map, so it can't make or receive melee attacks.
        /// </summary>
        public bool InMeleeReach(string attackerId, string targetId) => InMeleeReach(attackerId, targetId, Config.MeleeReach);

        /// <summary>
        /// Both on the map, within <paramref name="reach"/> and at most one level apart (SPRINT_3M M21 #7,
        /// <see cref="Elevation.InMeleeReach"/>): melee never reaches up or down a cliff.
        /// </summary>
        public bool InMeleeReach(string attackerId, string targetId, int reach) =>
            Positions.TryGetValue(attackerId, out var a)
            && Positions.TryGetValue(targetId, out var t)
            && Elevation.InMeleeReach(State.Map, a, t, reach);

        /// <summary>The high-ground hit bonus for an attack between the two right now (M21 #6), 0 if either is off the map.</summary>
        public int HeightAccuracy(string attackerId, string targetId) =>
            Positions.TryGetValue(attackerId, out var a) && Positions.TryGetValue(targetId, out var t)
                ? Elevation.Accuracy(State.Map, a, t)
                : 0;

        /// <summary>
        /// Nothing on the map blocks the line of sight between the two (SPRINT_3M M13). A combatant with no map
        /// position has nothing to block: range (or reach) is what keeps it from being targeted.
        /// </summary>
        public bool CanSee(string fromId, string toId) =>
            !Positions.TryGetValue(fromId, out var a)
            || !Positions.TryGetValue(toId, out var t)
            || LineOfSight.Clear(State.Map, a, t);

        /// <summary>
        /// Both combatants are on the map and at most <paramref name="range"/> cells apart, plus the high-ground range bonus
        /// (+1 per level the first stands above the second, max 3; SPRINT_3M M21 #8).
        /// </summary>
        public bool WithinRange(string attackerId, string targetId, int range) =>
            Positions.TryGetValue(attackerId, out var a)
            && Positions.TryGetValue(targetId, out var t)
            && Elevation.WithinRange(State.Map, a, t, range);
    }
}
