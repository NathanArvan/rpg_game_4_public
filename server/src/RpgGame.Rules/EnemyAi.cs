namespace RpgGame.Rules;

/// <summary>
/// The simplest enemy AI (3B.0, AP queues since 3B.2, abilities since 3B.3). Each AI combatant
/// first heals an ally in trouble if it has a ready heal (ABILITIES.md A13 step 1), then spends the
/// rest of its AP on the nearest living enemy: attack it if it is in reach; otherwise walk toward it
/// (one move, up to the whole movement budget) and attack with the AP left if the walk ends in
/// reach. If the target isn't in reach but a ready Charge gets next to it, it charges instead of
/// walking (step 3). An attack opens with a ready multi-target ability if it would hit two or more
/// enemies (step 2), or else a ready single-target melee ability (step 4; one that would put a new
/// condition on the target comes first), then basic melee attacks with what's left. Right after
/// healing, it uses a ready condition ability (3B.4, SPRINT_3B4 C14): a buff if someone it would
/// reach doesn't have it yet, or a debuff on its target if the target doesn't have it yet. With
/// nothing to do, it defends. It plans within the AP and movement its conditions leave it (3B.4 PR 3); one
/// whose conditions stop it acting (Stunned, or 0 AP) isn't planned (the Api locks it in with an empty plan),
/// and a Rooted one doesn't walk or charge: it attacks if it's in reach, else defends. A walk that would leave a
/// standing enemy's reach (an opportunity attack, 3B.6) becomes a Disengage if the AP allows, else it attacks the
/// enemy next to it instead; a Charge that would provoke isn't used. A ready prepared reaction (3B.6 PR 2) ends the
/// queue instead of a lone Defend or leftover AP when its trigger could happen this round (<see cref="Finish"/>):
/// Brace, Overwatch, and (PR 3) Parry when an enemy is in reach, Intercept for a hurt ally with an enemy next to it.
/// Line of sight (3M PR 3, SPRINT_3M M23): every reach and range check also needs sight (a melee strike, a heal, a
/// condition, Cleave's targets, the reactions it readies), and a combatant with a ranged attack ability (Firebolt, Twin
/// Shot) is a shooter: when its target is out of reach it shoots it if it sees it from where it stands, else walks to the
/// nearest cell it would see it from and shoots, else closes in as before and shoots if the walk ends in sight.
/// </summary>
/// <remarks>
/// <para>Pure and deterministic: same input, same plans. No dice, no I/O.</para>
/// <para>A combatant's team is its <see cref="CombatantState.Team"/>, or its entry in
/// <c>teamById</c> when that's empty; who is an ally or an enemy is then decided by
/// <see cref="Relations.Between"/>. Combatants with no team either way are ignored.</para>
/// <para>AI combatants plan in order and avoid the walks already chosen by earlier ones (same cell
/// at the same step would block both). They don't predict where players will move, and an earlier
/// walker may still bump into a later AI combatant that ends up standing still; those cases are left
/// to the normal movement rules. Fleeing, focus fire and vision come later (3D.1+).</para>
/// </remarks>
public static class EnemyAi
{
    /// <param name="state">Encounter state at the start of planning.</param>
    /// <param name="teamById">Team of every combatant. Combatants missing from it are ignored as targets.</param>
    /// <param name="aiCombatantIds">Combatants to plan for, in priority order (earlier ones claim cells first).</param>
    /// <returns>One action queue per living AI combatant, in <paramref name="aiCombatantIds"/> order.
    /// Every queue fits the combatant's AP budget.</returns>
    public static Dictionary<string, IReadOnlyList<PlannedAction>> PlanRound(
        EncounterState state,
        IReadOnlyDictionary<string, string> teamById,
        IReadOnlyList<string> aiCombatantIds,
        RulesConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(teamById);
        ArgumentNullException.ThrowIfNull(aiCombatantIds);
        config ??= RulesConfig.Default;

        // Everyone with a team filled in, so relations can be asked of Relations alone.
        state = state with
        {
            Combatants = state.Combatants
                .Select(c => c.Team.Length > 0 || !teamById.TryGetValue(c.Id, out var team) ? c : c with { Team = team })
                .ToList(),
        };
        var byId = state.Combatants.ToDictionary(c => c.Id);

        // Hidden enemies (3C.3, SPRINT_3C H8): the AI doesn't know they're there, so it plans as if they weren't (no target,
        // no threat, no reason to Brace, no cell to walk around: the resolver blocks a walk that runs into one). Each AI team
        // plans on its own view.
        if (state.Combatants.Any(c => c.Hidden && !c.IsDefeated))
        {
            var teams = aiCombatantIds.Where(byId.ContainsKey).Select(id => byId[id].Team).Distinct().ToList();
            if (teams.Count > 1)
            {
                var byTeam = teams.ToDictionary(t => t, t => PlanRound(state, teamById,
                    aiCombatantIds.Where(id => byId.TryGetValue(id, out var c) && c.Team == t).ToList(), config));
                var merged = new Dictionary<string, IReadOnlyList<PlannedAction>>();
                foreach (var id in aiCombatantIds)
                    if (byId.TryGetValue(id, out var c) && byTeam[c.Team].TryGetValue(id, out var q)) merged[id] = q;
                return merged;
            }
            if (teams.Count == 1)
            {
                var team = teams[0];
                state = state with
                {
                    Combatants = state.Combatants.Where(c => !c.Hidden || c.IsDefeated || (team.Length > 0 && c.Team == team)).ToList(),
                };
                byId = state.Combatants.ToDictionary(c => c.Id);
            }
        }
        var aiSet = aiCombatantIds.ToHashSet();

        // Cells held by anyone who won't be walking away this round, with the holder's team: everyone except AI
        // combatants. (AI combatants are added back below if they end up not moving.) A walk may pass through an
        // ally's cell but not end there (SPRINT_3M B5). A body can be passed through by anyone (at a cost, M20) but never
        // ended on (BodyMarker); two combatants on one cell block everyone (team ""). Players might move away, but the
        // AI doesn't try to predict that.
        // (Not ToDictionary: a state saved before the stacking fix can still have two combatants on one cell.)
        var blockers = new Dictionary<GridPosition, string>();
        foreach (var c in state.Combatants.Where(c => c.Position.HasValue && (!aiSet.Contains(c.Id) || c.IsDefeated)))
            blockers[c.Position!.Value] = blockers.ContainsKey(c.Position!.Value) ? "" : c.IsDefeated ? BodyMarker : c.Team;
        var occupied = state.Combatants
            .Where(c => c.Position.HasValue)
            .Select(c => c.Position!.Value)
            .ToHashSet();
        var reservedPaths = new List<List<GridPosition>>();
        var plans = new Dictionary<string, IReadOnlyList<PlannedAction>>();

        foreach (var id in aiCombatantIds)
        {
            if (!byId.TryGetValue(id, out var self) || self.IsDefeated) continue;
            if (self.Team.Length == 0) continue;
            // Budgets from conditions and Channeling where it starts the round (C6, SPRINT_3M M16).
            var budget = Channeling.WithBudget(self, state.Map);
            if (ConditionMath.CannotAct(self.Profile, budget))
            {
                if (self.Position is { } stuck) blockers[stuck] = self.Team;
                continue; // skips the round (SPRINT_3B4 C8)
            }
            // Plan within this round's budgets (C6).
            self = self with { Profile = ConditionMath.EffectiveProfile(self.Profile, budget) };
            bool rooted = ConditionMath.IsBlocked(self.Conditions, BlockKind.Move);

            // Not on the map (no position): it can't move, melee or reach anyone, so it just defends.
            if (self.Position is not { } from)
            {
                plans[id] = [PlannedAction.Defend()];
                continue;
            }

            // Spotted, with a ready Hide and no enemy seeing it (3C.3, SPRINT_3C H8): it slips back into hiding.
            if (!self.Hidden && ChooseHide(state, self, from) is { } hide)
            {
                plans[id] = [PlannedAction.Ability(hide.Id)];
                blockers[from] = self.Team;
                continue;
            }

            // Step 1: heal an ally in trouble first (it resolves in tick 1, before any walk).
            var queue = new List<PlannedAction>();
            int apLeft = self.Profile.MaxAp;
            if (ChooseHeal(state, self, from, apLeft) is { } heal)
            {
                queue.Add(heal.Action);
                apLeft -= heal.Ability.ApCost;
            }

            var target = FindTarget(state, self, from);

            // Condition step (3B.4): a buff or a debuff, from where it stands, in tick 1.
            if (target is not null && ChooseConditionAbility(state, self, from, target, apLeft) is { } condition)
            {
                queue.Add(condition.Action);
                apLeft -= condition.Ability.ApCost;
            }

            if (target is null)
            {
                plans[id] = Finish(queue, state, self, from, config);
                blockers[from] = self.Team;
                continue;
            }

            var targetPos = target.Position!.Value;
            if (InReach(state, from, targetPos, config))
            {
                AddAttacks(queue, state, self, from, target, apLeft, config);
                plans[id] = Finish(queue, state, self, from, config);
                blockers[from] = self.Team;
                continue;
            }

            // A shooter (3M PR 3, SPRINT_3M M23) that sees its target from here shoots it from where it stands.
            bool shooter = IsShooter(self);
            if (shooter && Sees(state, from, targetPos))
            {
                AddShots(queue, state, self, from, target, apLeft, config);
                plans[id] = Finish(queue, state, self, from, config);
                blockers[from] = self.Team;
                continue;
            }

            if (rooted)
            {
                plans[id] = Finish(queue, state, self, from, config); // can't close the distance
                blockers[from] = self.Team;
                continue;
            }

            // A shooter that can't see its target walks to the nearest cell it would shoot from, then shoots.
            if (shooter && apLeft >= config.MoveApCost
                && ChooseShootingSpot(state, self, from, target, apLeft - config.MoveApCost, config, occupied, blockers, reservedPaths) is { } spotPath)
            {
                var spot = spotPath[^1];
                reservedPaths.Add(spotPath);
                occupied.Add(spot);
                blockers[spot] = self.Team;
                queue.Add(PlannedAction.Move(spot.X, spot.Y));
                AddShots(queue, state, self, spot, target, apLeft - config.MoveApCost, config);
                plans[id] = Finish(queue, state, self, spot, config);
                continue;
            }

            // Step 3: a ready Charge that gets next to the target closes and strikes in one tick. One that would run out
            // of a standing enemy's reach (an opportunity attack, 3B.6) is left to the walk below, which can Disengage.
            if (ChooseCharge(state, self, from, target, apLeft, config, occupied, blockers, reservedPaths) is { } charge
                && !Provokes(state, self, charge.Path, config))
            {
                var end = charge.Path[^1];
                reservedPaths.Add(charge.Path);
                occupied.Add(end);
                blockers[end] = self.Team;
                queue.Add(PlannedAction.Ability(charge.Ability.Id, target.Id));
                AddAttacks(queue, state, self, end, target, apLeft - charge.Ability.ApCost, config);
                plans[id] = Finish(queue, state, self, end, config);
                continue;
            }

            var path = apLeft >= config.MoveApCost
                ? ChooseMove(state, self, from, targetPos, self.Profile.MovementRange, occupied, blockers, reservedPaths)
                : null;
            if (path is null)
            {
                plans[id] = Finish(queue, state, self, from, config); // boxed in (or out of AP)
                blockers[from] = self.Team;
                continue;
            }

            // A walk out of a standing enemy's reach provokes an opportunity attack (3B.6, SPRINT_3B6 X15): Disengage
            // for it if the AP allows, else stay and fight the enemy next to it.
            bool disengage = false;
            if (Provokes(state, self, path, config))
            {
                if (apLeft >= config.ApCost(ActionType.Disengage, self.Profile)) // a trait may make it cheaper (SPRINT_H2_1 T6)
                    disengage = true;
                else if (AdjacentEnemy(state, self, from, config) is { } adjacent)
                {
                    AddAttacks(queue, state, self, from, adjacent, apLeft, config);
                    plans[id] = Finish(queue, state, self, from, config);
                    blockers[from] = self.Team;
                    continue;
                }
            }

            var destination = path[^1];
            reservedPaths.Add(path);
            occupied.Add(destination);
            blockers[destination] = self.Team;
            queue.Add(disengage
                ? PlannedAction.Disengage(destination.X, destination.Y)
                : PlannedAction.Move(destination.X, destination.Y));
            // Strike with what's left if the walk ends in reach (the target may still step away); a shooter that ends
            // the walk out of reach but in sight shoots instead.
            int apAfterWalk = apLeft - config.ApCost(disengage ? ActionType.Disengage : ActionType.Move, self.Profile);
            if (InReach(state, destination, targetPos, config))
                AddAttacks(queue, state, self, destination, target, apAfterWalk, config);
            else if (shooter && Sees(state, destination, targetPos))
                AddShots(queue, state, self, destination, target, apAfterWalk, config);
            plans[id] = Finish(queue, state, self, destination, config);
        }

        // A Hidden AI combatant holds (3C.3, SPRINT_3C H8) until an enemy is within reach of an attack or a Charge: unless its
        // queue strikes before it walks anywhere (a walk up would get it spotted at the end of that tick, H3), it plans
        // nothing at all (an empty queue gives nothing away) and waits in hiding.
        foreach (var id in plans.Keys.ToList())
            if (byId[id].Hidden && !StrikesBeforeWalking(byId[id], plans[id]))
                plans[id] = [];

        if (config.Stamina is { } rules)
            foreach (var id in plans.Keys.ToList())
                plans[id] = Pace(plans[id], byId[id], rules);
        return plans;
    }

    /// <summary>
    /// Stamina rules only (SPRINT_STAMINA_PROTOTYPE P7): above half stamina the queue stays; at or below half it keeps its
    /// first attack; an attack that would leave the attacker Winded is dropped. No Defend: AP held back is the rest.
    /// </summary>
    private static List<PlannedAction> Pace(IReadOnlyList<PlannedAction> queue, CombatantState self, StaminaRules rules)
    {
        var kept = queue.Where(a => a.Type != ActionType.Defend).ToList();
        if (self.Profile.Stamina is not { } stamina) return kept;
        int left = self.Stamina ?? stamina.Max;
        if (left > stamina.Max / 2.0) return kept;
        bool attacked = false;
        return kept.Where(a =>
        {
            if (!StaminaMath.IsAttack(a, self.Profile)) return true;
            // A prepared attack is judged by what it costs when it fires.
            int cost = a.Type == ActionType.Ability ? StaminaMath.Cost(self.Profile.FindAbility(a.AbilityId)!, rules) : rules.AttackCost;
            if (attacked || left <= cost) return false;
            return attacked = true;
        }).ToList();
    }

    /// <summary>The queue attacks an enemy before any plain move or Disengage (a Charge strikes as it moves).</summary>
    private static bool StrikesBeforeWalking(CombatantState self, IReadOnlyList<PlannedAction> queue)
    {
        foreach (var action in queue)
        {
            if (action.Type is ActionType.Move or ActionType.Disengage) return false;
            if (Strikes(self, action)) return true;
        }
        return false;
    }

    /// <summary>An action that attacks an enemy, and so would reveal a Hidden combatant (SPRINT_3C H4).</summary>
    private static bool Strikes(CombatantState self, PlannedAction action) => action.Type switch
    {
        ActionType.MeleeAttack or ActionType.RangedAttack => true,
        ActionType.Ability => self.Profile.FindAbility(action.AbilityId) is { } a
            && a.Activation == AbilityActivation.Active
            && a.Targeting.Filter == TargetFilter.Enemy
            && AllEffects(a).Any(e => e is AttackEffect or ApplyConditionEffect),
        _ => false,
    };

    /// <summary>
    /// A ready Hide (an ability with a <see cref="HideEffect"/>, SPRINT_3C H8) worth using: no standing enemy it knows of
    /// sees <paramref name="from"/>, so it would work.
    /// </summary>
    private static AbilityDefinition? ChooseHide(EncounterState state, CombatantState self, GridPosition from)
    {
        var hide = self.Profile.Abilities.FirstOrDefault(a => a.Effects.OfType<HideEffect>().Any()
            && !a.NeedsCell // Vanish moves first: the AI hides where it stands
            && Ready(state, self, a, self.Profile.MaxAp, from));
        if (hide is null) return null;
        bool seen = state.Combatants.Any(c => !c.IsDefeated && Relations.Between(self, c) == Relation.Enemy
                                              && Vision.CombatantSees(state.Map, c, from));
        return seen ? null : hide;
    }

    /// <summary>
    /// The end of a queue (3B.6, SPRINT_3B6 X15): a ready prepared reaction the AP left pays for, whose trigger could
    /// plausibly happen this round from where the queue leaves the AI (<see cref="ChooseReaction"/>), goes last. Otherwise
    /// an empty queue defends.
    /// </summary>
    private static List<PlannedAction> Finish(
        List<PlannedAction> queue, EncounterState state, CombatantState self, GridPosition end, RulesConfig config)
    {
        int apLeft = self.Profile.MaxAp - PlanValidator.ApCost(queue, self.Profile, config);
        if (ChooseReaction(state, self, end, apLeft, config) is { } reaction)
            queue.Add(PlannedAction.Ability(reaction.Id));
        else if (queue.Count == 0)
            queue.Add(PlannedAction.Defend());
        return queue;
    }

    /// <summary>
    /// A ready, affordable prepared reaction worth watching with from <paramref name="at"/> (SPRINT_3B6 X15): Brace
    /// (<see cref="TriggerKind.EnemyEntersReach"/>) if a standing enemy outside its reach could walk into it this round
    /// (within that enemy's movement + reach); Overwatch (<see cref="TriggerKind.EnemyMovesWithin"/>) if a standing enemy
    /// that can move could end a step within its range; Parry (<see cref="TriggerKind.Attacked"/>, 3B.6 PR 3) if a standing
    /// enemy is in melee reach of <paramref name="at"/>; Intercept (<see cref="TriggerKind.AllyAttacked"/>) if an ally within
    /// its range of <paramref name="at"/> is below half HP and has a standing enemy next to it. Judged from where everyone
    /// stands now; loadout order.
    /// </summary>
    private static AbilityDefinition? ChooseReaction(
        EncounterState state, CombatantState self, GridPosition at, int apLeft, RulesConfig config)
    {
        int reach = config.MeleeReach;
        var living = state.Combatants.Where(c => IsLivingEnemy(self, c)).ToList();
        var enemies = living
            .Select(c => (At: c.Position!.Value, Distance: at.ChebyshevDistanceTo(c.Position!.Value),
                          Move: ConditionMath.IsBlocked(c.Conditions, BlockKind.Move) ? 0 : ConditionMath.EffectiveMovementRange(c.Profile, c.Conditions)))
            .Where(e => e.Move > 0)
            .ToList();
        // On a map with walls (3M PR 3), a movement trigger only fires on a cell the watcher sees: some floor cell within
        // its range that the enemy could get to (by distance) must be in sight.
        bool CouldStepIntoView((GridPosition At, int Distance, int Move) e, int range) =>
            !state.Map.HasSightBlockers || CellsWithin(state.Map, at, range).Any(c =>
                c.ChebyshevDistanceTo(e.At) <= e.Move && Sees(state, at, c));
        bool EnemyInReach() => living.Any(c => InReach(state, at, c.Position!.Value, config));
        bool HurtAllyUnderAttack(int range) => state.Combatants.Any(ally =>
            !ally.IsDefeated && ally.Position is { } allyAt && ally.Team.Length > 0
            && Relations.Between(self, ally) == Relation.Ally
            && Elevation.InMeleeReach(state.Map, at, allyAt, range) // stepping in: not across a cliff (M21 #7)
            && Sees(state, at, allyAt)
            && ally.Hp * 2 < ally.MaxHp
            && living.Any(c => Elevation.InMeleeReach(state.Map, c.Position!.Value, allyAt, reach)));
        return self.Profile.Abilities.FirstOrDefault(a =>
            a is { IsPrepared: true, Trigger: { } trigger } && a.ApCost <= apLeft && self.CooldownLeft(a.Id) == 0
            && trigger.Kind switch
            {
                TriggerKind.EnemyEntersReach => enemies.Any(e => e.Distance > reach && e.Distance <= e.Move + reach
                                                                 && CouldStepIntoView(e, reach)),
                TriggerKind.EnemyMovesWithin => enemies.Any(e => e.Distance <= (trigger.Range ?? reach) + e.Move
                                                                 && CouldStepIntoView(e, trigger.Range ?? reach)),
                TriggerKind.Attacked => EnemyInReach(),
                TriggerKind.AllyAttacked => HurtAllyUnderAttack(trigger.Range ?? reach),
                _ => false,
            });
    }

    /// <summary>
    /// Appends the attacks on an adjacent <paramref name="target"/> that <paramref name="apLeft"/> pays
    /// for, made from <paramref name="at"/>: a ready multi-target ability if it would hit two or more
    /// enemies from there (ABILITIES.md A13 step 2), a ready single-target melee ability (step 4), then
    /// as many basic melee attacks as the AP left covers.
    /// </summary>
    private static void AddAttacks(
        List<PlannedAction> queue, EncounterState state, CombatantState self, GridPosition at, CombatantState target,
        int apLeft, RulesConfig config)
    {
        if (AutoAttackAbility(state, self, at, apLeft) is { } multi)
        {
            queue.Add(PlannedAction.Ability(multi.Id));
            apLeft -= multi.ApCost;
        }
        if (MeleeAttackAbility(state, self, at, target, apLeft, config) is { } ability)
        {
            queue.Add(PlannedAction.Ability(ability.Id, target.Id));
            apLeft -= ability.ApCost;
        }
        AddMelees(queue, target.Id, apLeft, config);
    }

    /// <summary>
    /// Step 3 (ABILITIES.md A13): a ready ability that moves to its target and attacks it in melee
    /// (Charge), if <paramref name="target"/> is within its range and the walk to the free cell next to
    /// the target (found the way the resolver finds it) fits the move's cells (and the movement budget,
    /// if it uses it) along a clear path. The charger takes that path.
    /// </summary>
    private static (AbilityDefinition Ability, List<GridPosition> Path)? ChooseCharge(
        EncounterState state, CombatantState self, GridPosition from, CombatantState target, int apLeft, RulesConfig config,
        HashSet<GridPosition> occupied, Dictionary<GridPosition, string> blockers, List<List<GridPosition>> reservedPaths)
    {
        var targetPos = target.Position!.Value;
        foreach (var ability in self.Profile.Abilities)
        {
            if (!Ready(state, self, ability, apLeft, from)
                || ability.Targeting is not { Kind: TargetKind.Combatant, Filter: TargetFilter.Enemy }
                || ability.Move is not { To: MoveTo.Target } move
                || !ability.Effects.Any(e => e is AttackEffect { Roll: AttackKind.Melee })
                || !Elevation.WithinRange(state.Map, from, targetPos, ability.Targeting.Range))
                continue;

            var obstacles = ObstaclesFor(state, self);
            if (RoundResolver.DestinationNear(from, targetPos, config.MeleeReach, state.Map,
                    c => !occupied.Contains(c), obstacles) is not { } end || end == from)
                continue;
            int cap = move.UsesMovementBudget ? Math.Min(move.MaxCells, self.Profile.MovementRange) : move.MaxCells;
            if (Pathfinder.Path(state.Map, from, end, obstacles) is not { } path
                || Pathfinder.CostOf(state.Map, path, obstacles) > cap) continue;
            if (PathIsClear(path, self.Team, blockers, reservedPaths)) return (ability, path);
        }
        return null;
    }

    /// <summary>
    /// A ready, affordable, active ability of the loadout (not on cooldown). One that requires Channeling (SPRINT_3M M23,
    /// PR 4) only when used from a ley cell (<paramref name="at"/>, where it would be used).
    /// </summary>
    private static bool Ready(EncounterState state, CombatantState self, AbilityDefinition a, int apLeft, GridPosition at) =>
        a.Activation == AbilityActivation.Active && a.ApCost <= apLeft && self.CooldownLeft(a.Id) == 0
        && (!a.RequiresChanneling || state.Map.LeyAt(at) is not null);

    /// <summary>
    /// Step 1 (ABILITIES.md A13): a ready single-target heal on an ally (or itself, if the heal allows)
    /// within its range and sight from where it stands now, who is Downed or Stable (if the heal can revive) or
    /// below half HP. Downed allies first, then the lowest share of HP, then state order.
    /// </summary>
    private static (AbilityDefinition Ability, PlannedAction Action)? ChooseHeal(
        EncounterState state, CombatantState self, GridPosition from, int apLeft)
    {
        foreach (var ability in self.Profile.Abilities)
        {
            if (!Ready(state, self, ability, apLeft, from) || ability.Targeting.Kind != TargetKind.Combatant) continue;
            if (ability.Effects.OfType<HealEffect>().FirstOrDefault() is not { } heal) continue;
            if (ability.Effects.Any(e => e is AttackEffect)) continue;

            var patient = state.Combatants
                .Select((c, index) => (c, index))
                .Where(x => x.c.Team.Length > 0
                            && x.c.Status != CombatantStatus.Dead
                            && Relations.Between(self, x.c) != Relation.Enemy
                            && Relations.Matches(self, x.c, ability.Targeting)
                            && x.c.Position is { } p && Elevation.WithinRange(state.Map, from, p, ability.Targeting.Range)
                            && (x.c.Id == self.Id || Sees(state, from, p))
                            && NeedsHealing(x.c, ability.Targeting, heal))
                .OrderBy(x => x.c.Status == CombatantStatus.Downed ? 0 : 1)
                .ThenBy(x => (double)x.c.Hp / Math.Max(1, x.c.MaxHp))
                .ThenBy(x => x.index)
                .Select(x => x.c)
                .FirstOrDefault();
            if (patient is not null)
                return (ability, PlannedAction.Ability(ability.Id, patient.Id));
        }
        return null;
    }

    private static bool NeedsHealing(CombatantState c, Targeting targeting, HealEffect heal) => c.Status switch
    {
        CombatantStatus.Downed => heal.CanRevive || targeting.Filter == TargetFilter.DownedAlly,
        CombatantStatus.Stable => heal.CanRevive && targeting.Filter != TargetFilter.DownedAlly,
        CombatantStatus.Standing => targeting.Filter != TargetFilter.DownedAlly && c.Hp * 2 < c.MaxHp,
        _ => false,
    };

    /// <summary>
    /// Step 2 (ABILITIES.md A13): a ready <see cref="TargetKind.Auto"/> attack ability on enemies that
    /// would catch at least two standing enemies within its range and sight of <paramref name="at"/>.
    /// </summary>
    private static AbilityDefinition? AutoAttackAbility(EncounterState state, CombatantState self, GridPosition at, int apLeft) =>
        self.Profile.Abilities.FirstOrDefault(a =>
            Ready(state, self, a, apLeft, at)
            && a.Targeting is { Kind: TargetKind.Auto, Filter: TargetFilter.Enemy }
            && AllEffects(a).Count > 0
            && AllEffects(a).All(e => e is AttackEffect)
            && state.Combatants.Count(c => IsLivingEnemy(self, c)
                                           && Reaches(state.Map, a, at, c.Position!.Value)
                                           && Sees(state, at, c.Position!.Value)) >= 2);

    /// <summary>
    /// Whether an ability used from <paramref name="at"/> reaches <paramref name="target"/>, as the resolver checks it:
    /// melee reach (heights count, SPRINT_3M M21 #7) for one that attacks in melee, else its range with the high-ground
    /// bonus (#8).
    /// </summary>
    private static bool Reaches(BattleMap map, AbilityDefinition a, GridPosition at, GridPosition target) =>
        AllEffects(a).Any(e => e is AttackEffect { Roll: AttackKind.Melee })
            ? Elevation.InMeleeReach(map, at, target, a.Targeting.Range)
            : Elevation.WithinRange(map, at, target, a.Targeting.Range);

    /// <summary>
    /// The first loadout ability that is a single-target melee attack on an enemy (possibly with
    /// conditions on hit), ready (no cooldown) and affordable. Abilities count as stronger than a basic
    /// swing; one that would put a condition on <paramref name="target"/> that it doesn't have yet comes
    /// first (3B.4).
    /// </summary>
    private static AbilityDefinition? MeleeAttackAbility(
        EncounterState state, CombatantState self, GridPosition at, CombatantState target, int apLeft, RulesConfig config) =>
        self.Profile.Abilities
            .Where(a => Ready(state, self, a, apLeft, at)
                        && a.Targeting is { Kind: TargetKind.Combatant, Filter: TargetFilter.Enemy }
                        && a.Targeting.Range >= config.MeleeReach
                        && a.Effects.Any(e => e is AttackEffect)
                        && a.Effects.All(e => e is AttackEffect { Roll: AttackKind.Melee } or ApplyConditionEffect))
            .OrderBy(a => AddsCondition(a, target) ? 0 : 1) // stable: otherwise loadout order
            .FirstOrDefault();

    /// <summary>An ability's effects including its channeled ones (an ability that requires Channeling keeps them all there).</summary>
    private static IReadOnlyList<AbilityEffect> AllEffects(AbilityDefinition a) =>
        a.Channeled is { } block ? [.. a.Effects, .. block.Effects] : a.Effects;

    /// <summary>
    /// How much the AI likes ending a walk on <paramref name="cell"/> for ley energy (SPRINT_3M M23, PR 4): the cell's power
    /// for a combatant with affinities, else 0. A tie-break only, among otherwise equally good cells.
    /// </summary>
    private static int LeyPreference(EncounterState state, CombatantState self, GridPosition cell) =>
        self.Profile.Affinities.Count == 0 ? 0 : state.Map.LeyAt(cell)?.Power ?? 0;

    /// <summary>Whether the ability would put at least one condition on <paramref name="c"/> that it doesn't have.</summary>
    private static bool AddsCondition(AbilityDefinition a, CombatantState c) =>
        a.ConditionEffects.Any(e => !c.HasCondition(e.Condition.Id));

    /// <summary>
    /// The condition step (3B.4, SPRINT_3B4 C14): the first ready ability that only applies conditions and
    /// would add one someone doesn't have yet, from where the AI stands. Buffs (no harmful condition) go on
    /// itself or allies it reaches: for a <see cref="TargetKind.Self"/> or <see cref="TargetKind.Auto"/> one,
    /// if anyone it would affect lacks it; for a chosen ally, itself first, then allies in state order.
    /// Debuffs (all harmful) go on <paramref name="target"/>, the enemy it's after, if it's in range and lacks one.
    /// </summary>
    private static (AbilityDefinition Ability, PlannedAction Action)? ChooseConditionAbility(
        EncounterState state, CombatantState self, GridPosition from, CombatantState target, int apLeft)
    {
        foreach (var ability in self.Profile.Abilities)
        {
            if (!Ready(state, self, ability, apLeft, from) || ability.Effects.Count == 0
                || !ability.Effects.All(e => e is ApplyConditionEffect))
                continue;
            var t = ability.Targeting;
            bool InRange(CombatantState c) =>
                c.Id == self.Id || (c.Position is { } p && Elevation.WithinRange(state.Map, from, p, t.Range) && Sees(state, from, p));

            if (ability.ConditionEffects.All(e => e.Condition.Harmful))
            {
                if (t is { Kind: TargetKind.Combatant, Filter: TargetFilter.Enemy } && InRange(target) && AddsCondition(ability, target))
                    return (ability, PlannedAction.Ability(ability.Id, target.Id));
                continue;
            }
            if (ability.ConditionEffects.Any(e => e.Condition.Harmful)) continue; // mixed: not used by the AI

            var allies = state.Combatants
                .Where(c => !c.IsDefeated && c.Team.Length > 0 && Relations.Matches(self, c, t) && InRange(c))
                .OrderBy(c => c.Id == self.Id ? 0 : 1) // stable: then state order
                .ToList();
            switch (t.Kind)
            {
                case TargetKind.Self when AddsCondition(ability, self):
                    return (ability, PlannedAction.Ability(ability.Id));
                case TargetKind.Auto when t.Filter != TargetFilter.Enemy && allies.Any(c => AddsCondition(ability, c)):
                    return (ability, PlannedAction.Ability(ability.Id));
                case TargetKind.Combatant when t.Filter is TargetFilter.Ally or TargetFilter.Any:
                    if (allies.FirstOrDefault(c => AddsCondition(ability, c)) is { } ally)
                        return (ability, PlannedAction.Ability(ability.Id, ally.Id));
                    break;
            }
        }
        return null;
    }

    /// <summary>
    /// Whether walking <paramref name="path"/> would provoke an opportunity attack (3B.6, SPRINT_3B6 X2, X5), judged
    /// from where everyone stands now: some step leaves the melee reach of a standing enemy that makes opportunity
    /// attacks and isn't Stunned. It doesn't guess whether that enemy will be moving itself.
    /// </summary>
    private static bool Provokes(EncounterState state, CombatantState self, List<GridPosition> path, RulesConfig config)
    {
        int reach = config.MeleeReach;
        var reactors = state.Combatants
            .Where(c => !c.IsDefeated && c.Position.HasValue && c.Profile.OpportunityAttacks
                        && Relations.Between(self, c) == Relation.Enemy
                        && !ConditionMath.IsBlocked(c.Conditions, BlockKind.All))
            .Select(c => c.Position!.Value)
            .ToList();
        for (int step = 1; step < path.Count; step++)
            foreach (var at in reactors)
                if (Elevation.InMeleeReach(state.Map, at, path[step - 1], reach)
                    && !Elevation.InMeleeReach(state.Map, at, path[step], reach)
                    && Sees(state, at, path[step - 1]))
                    return true;
        return false;
    }

    /// <summary>A standing enemy within melee reach of <paramref name="at"/> (state order), or null.</summary>
    private static CombatantState? AdjacentEnemy(EncounterState state, CombatantState self, GridPosition at, RulesConfig config) =>
        state.Combatants.FirstOrDefault(c => !c.IsDefeated && c.Position is { } p && Relations.Between(self, c) == Relation.Enemy
                                             && InReach(state, at, p, config));

    /// <summary>
    /// Within melee reach of <paramref name="at"/> (not across a cliff, SPRINT_3M M21 #7) and in its line of sight (a melee
    /// strike needs both, SPRINT_3M M14).
    /// </summary>
    private static bool InReach(EncounterState state, GridPosition at, GridPosition target, RulesConfig config) =>
        Elevation.InMeleeReach(state.Map, at, target, config.MeleeReach) && Sees(state, at, target);

    /// <summary>Nothing on the map blocks the line of sight between the two cells (SPRINT_3M M13).</summary>
    private static bool Sees(EncounterState state, GridPosition a, GridPosition b) => LineOfSight.Clear(state.Map, a, b);

    /// <summary>The cells on the map within <paramref name="range"/> (Chebyshev) of <paramref name="at"/>, row by row.</summary>
    private static IEnumerable<GridPosition> CellsWithin(BattleMap map, GridPosition at, int range)
    {
        for (int y = Math.Max(0, at.Y - range); y <= Math.Min(map.Height - 1, at.Y + range); y++)
            for (int x = Math.Max(0, at.X - range); x <= Math.Min(map.Width - 1, at.X + range); x++)
                if (map.IsPassable(new GridPosition(x, y)))
                    yield return new GridPosition(x, y);
    }

    /// <summary>
    /// A ranged attack ability of the loadout that the AI shoots with (3M PR 3): active, aimed at chosen enemies, no move,
    /// and only ranged attacks (possibly with conditions on hit), like Firebolt or Twin Shot. Only combatants that have one
    /// shoot; everyone else closes to melee as before (so no shipped preset changes).
    /// </summary>
    private static bool IsRangedAttackAbility(AbilityDefinition a) =>
        a.Activation == AbilityActivation.Active
        && a.Targeting is { Kind: TargetKind.Combatant or TargetKind.Combatants, Filter: TargetFilter.Enemy }
        && a.Move is null
        && a.Effects.Any(e => e is AttackEffect)
        && a.Effects.All(e => e is AttackEffect { Roll: AttackKind.Ranged } or ApplyConditionEffect);

    /// <summary>A combatant that shoots: its loadout has a <see cref="IsRangedAttackAbility">ranged attack ability</see>.</summary>
    private static bool IsShooter(CombatantState self) => self.Profile.Abilities.Any(IsRangedAttackAbility);

    /// <summary>
    /// The shots at <paramref name="target"/> from <paramref name="at"/> that <paramref name="apLeft"/> pays for, only if
    /// the target is in sight from there (SPRINT_3M M23): a ready ranged attack ability with the target in its range,
    /// then basic ranged attacks with what's left.
    /// </summary>
    private static void AddShots(
        List<PlannedAction> queue, EncounterState state, CombatantState self, GridPosition at, CombatantState target,
        int apLeft, RulesConfig config)
    {
        var targetPos = target.Position!.Value;
        if (!Sees(state, at, targetPos)) return;
        if (self.Profile.Abilities.FirstOrDefault(a => IsRangedAttackAbility(a) && Ready(state, self, a, apLeft, at)
                && Elevation.WithinRange(state.Map, at, targetPos, a.Targeting.Range)) is { } ability)
        {
            queue.Add(PlannedAction.Ability(ability.Id, target.Id));
            apLeft -= ability.ApCost;
        }
        if (config.RangedApCost <= 0) return;
        for (; apLeft >= config.RangedApCost; apLeft -= config.RangedApCost)
            queue.Add(PlannedAction.Ranged(target.Id));
    }

    /// <summary>
    /// Where a shooter that can't see its target walks to shoot it (3M PR 3): the free cell it can reach within its
    /// movement that sees the target (within a ready ranged ability's range when one is affordable after the move),
    /// fewest cells walked first, then nearest the target, then top-to-bottom, left-to-right. A walk that would provoke
    /// an opportunity attack or isn't clear (see <see cref="PathIsClear"/>) is skipped. Null when there's none.
    /// </summary>
    private static List<GridPosition>? ChooseShootingSpot(
        EncounterState state, CombatantState self, GridPosition from, CombatantState target, int apAfterMove, RulesConfig config,
        HashSet<GridPosition> occupied, Dictionary<GridPosition, string> blockers, List<List<GridPosition>> reservedPaths)
    {
        var targetPos = target.Position!.Value;
        int? abilityRange = self.Profile.Abilities
            .Where(a => IsRangedAttackAbility(a) && !a.RequiresChanneling && Ready(state, self, a, apAfterMove, from))
            .Select(a => (int?)a.Targeting.Range)
            .FirstOrDefault();
        if (abilityRange is null && apAfterMove < config.RangedApCost) return null;

        var obstacles = ObstaclesFor(state, self);
        var reachable = Pathfinder.Reachable(state.Map, from, self.Profile.MovementRange, obstacles);
        var ordered = reachable
            .Where(kv => kv.Key != from && !occupied.Contains(kv.Key)
                         && (abilityRange is not { } r || Elevation.WithinRange(state.Map, kv.Key, targetPos, r))
                         && kv.Key.ChebyshevDistanceTo(targetPos) > config.MeleeReach
                         && Sees(state, kv.Key, targetPos))
            .OrderBy(kv => kv.Value)
            .ThenByDescending(kv => LeyPreference(state, self, kv.Key))
            .ThenByDescending(kv => state.Map.HeightAt(kv.Key)) // high ground on ties (SPRINT_3M M23, PR 6)
            .ThenBy(kv => kv.Key.ChebyshevDistanceTo(targetPos))
            .ThenBy(kv => kv.Key.Y)
            .ThenBy(kv => kv.Key.X)
            .Select(kv => kv.Key);
        foreach (var cell in ordered)
        {
            var path = Pathfinder.Path(state.Map, from, cell, obstacles);
            if (path is not null && !Provokes(state, self, path, config) && PathIsClear(path, self.Team, blockers, reservedPaths))
                return path;
        }
        return null;
    }

    /// <summary>Appends as many melee attacks on <paramref name="targetId"/> as <paramref name="apLeft"/> pays for.</summary>
    private static void AddMelees(List<PlannedAction> queue, string targetId, int apLeft, RulesConfig config)
    {
        if (config.MeleeApCost <= 0) { queue.Add(PlannedAction.Melee(targetId)); return; }
        for (; apLeft >= config.MeleeApCost; apLeft -= config.MeleeApCost)
            queue.Add(PlannedAction.Melee(targetId));
    }

    /// <summary>
    /// Nearest living enemy on the map by path cost around walls (SPRINT_3M M23; on an open map, the Chebyshev
    /// distance); ties go to the lowest HP, then to state order. An enemy the map walls off entirely is ignored.
    /// </summary>
    private static CombatantState? FindTarget(EncounterState state, CombatantState self, GridPosition from)
    {
        var costs = state.Map.IsPlain ? null : Pathfinder.Reachable(state.Map, from, int.MaxValue);
        int? Cost(GridPosition p) => costs is null ? from.ChebyshevDistanceTo(p) : costs.TryGetValue(p, out var c) ? c : null;
        return state.Combatants
            .Select((c, index) => (c, index))
            .Where(x => IsLivingEnemy(self, x.c) && Cost(x.c.Position!.Value) is not null)
            .OrderBy(x => Cost(x.c.Position!.Value))
            .ThenBy(x => x.c.Hp)
            .ThenBy(x => x.index)
            .Select(x => x.c)
            .FirstOrDefault();
    }

    /// <summary>
    /// What the AI's paths respect, as the resolver will see it in tick 1 (SPRINT_3M M8): everyone else on the map
    /// where they stand now (standing enemies and bodies block, allies can be passed through).
    /// </summary>
    private static PathObstacles ObstaclesFor(EncounterState state, CombatantState self) =>
        PathObstacles.For(self, state.Combatants.Where(c => c.Position.HasValue).Select(c => (c, c.Position!.Value, c.IsDefeated)));

    /// <summary>A standing enemy on the map with a known team (the AI never goes after someone already down).</summary>
    private static bool IsLivingEnemy(CombatantState self, CombatantState c) =>
        !c.IsDefeated && c.Position.HasValue && c.Team.Length > 0 && Relations.Between(self, c) == Relation.Enemy;

    /// <summary>
    /// Picks where to walk (SPRINT_3M M23): among the free cells the walker can reach within its movement range (by path,
    /// around walls and standing enemies, through allies), the one closest to the target by path cost around walls (an
    /// adjacent cell when one is reachable). Ties prefer, for a combatant with ley affinities, the strongest ley cell (SPRINT_3M
    /// M23, PR 4), then the higher cell (PR 6), then cells straight in line with the target, then a shorter walk,
    /// then top-to-bottom, left-to-right. A cell is skipped if its path would end on a held cell or step onto the same
    /// cell at the same moment as another AI's walk (equal Speed would stop both). On an open map with nobody in the way
    /// this is the pre-3M choice.
    /// </summary>
    /// <returns>The full path including the start cell, or null if no free cell is in range.</returns>
    private static List<GridPosition>? ChooseMove(
        EncounterState state,
        CombatantState self,
        GridPosition from,
        GridPosition target,
        int range,
        HashSet<GridPosition> occupied,
        Dictionary<GridPosition, string> blockers,
        List<List<GridPosition>> reservedPaths)
    {
        var map = state.Map;
        var obstacles = ObstaclesFor(state, self);
        var reachable = Pathfinder.Reachable(map, from, range, obstacles);
        var field = Pathfinder.DistanceField(map, target);
        int? ToTarget(GridPosition c) => Pathfinder.FieldAt(map, field, c);

        // Never walk away from the target: only cells that get closer than standing still.
        int standingDistance = ToTarget(from) ?? from.ChebyshevDistanceTo(target);
        var ordered = reachable
            .Where(kv => kv.Key != from && !occupied.Contains(kv.Key) && ToTarget(kv.Key) is { } d && d < standingDistance)
            .Select(kv => kv.Key)
            .OrderBy(c => ToTarget(c))
            .ThenByDescending(c => LeyPreference(state, self, c))
            .ThenByDescending(c => map.HeightAt(c)) // high ground on ties (SPRINT_3M M23, PR 6)
            .ThenBy(c => Math.Abs(c.X - target.X) + Math.Abs(c.Y - target.Y))
            .ThenBy(c => reachable[c])
            .ThenBy(c => c.Y)
            .ThenBy(c => c.X)
            .ToList();

        foreach (var cell in ordered)
        {
            var path = Pathfinder.Path(map, from, cell, obstacles);
            if (path is not null && PathIsClear(path, self.Team, blockers, reservedPaths)) return path;
        }

        // Nothing clear: take the best cell anyway and let the movement rules sort it out.
        return ordered.Count > 0 ? Pathfinder.Path(map, from, ordered[0], obstacles) : null;
    }

    /// <summary>The blockers entry for a body's cell: anyone may pass, nobody may end there (SPRINT_3M B1, M20).</summary>
    private const string BodyMarker = "\0body";

    /// <summary>
    /// Whether a walk gets through: no cell on it is held by an enemy (an ally's cell or a body can be passed through,
    /// SPRINT_3M B1, M20, but not ended on), and it never steps onto the cell another AI walker is on at that moment.
    /// </summary>
    private static bool PathIsClear(
        List<GridPosition> path, string team, Dictionary<GridPosition, string> blockers, List<List<GridPosition>> reservedPaths)
    {
        for (int step = 1; step < path.Count; step++)
        {
            if (blockers.TryGetValue(path[step], out var holderTeam)
                && (step == path.Count - 1 || (holderTeam != BodyMarker && (team.Length == 0 || holderTeam != team))))
                return false;
            foreach (var other in reservedPaths)
            {
                // Where the other walker stands at this step (it waits at its destination once done).
                var theirs = other[Math.Min(step, other.Count - 1)];
                if (theirs == path[step]) return false;
            }
        }
        return true;
    }
}
