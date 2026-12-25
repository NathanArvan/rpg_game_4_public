namespace RpgGame.Rules;

/// <summary>Result of <see cref="PlanValidator.Validate"/>.</summary>
/// <param name="Error">Null when the queue is legal; otherwise why not (shown to the player).</param>
/// <param name="ApSpent">AP the whole queue costs.</param>
/// <param name="MoveCellsUsed">Cells the queue's moves cover, measured along the projected route.</param>
public sealed record PlanCheck(string? Error, int ApSpent, int MoveCellsUsed)
{
    public bool IsValid => Error is null;
}

/// <summary>
/// Budget rules for one combatant's action queue (roadmap 3B.2): the queue's total AP cost must
/// fit <see cref="CombatProfile.MaxAp"/>, and all of its moves together may cover at most
/// <see cref="CombatProfile.MovementRange"/> cells. Each move is measured along the map's path (around walls,
/// SPRINT_3M M10) from where the earlier queued moves would leave the combatant, ignoring everyone else (who may
/// make it detour or block it at resolution); a wall or walled-off target is rejected.
/// Ability entries (3B.3) must name a loadout ability that isn't on cooldown, appear at most once
/// if the ability has a cooldown, and carry the target shape its targeting kind needs.
/// Disengage (3B.6) counts as a move for the budget, the route and Rooted. A prepared reaction (3B.6, SPRINT_3B6 X7)
/// takes no target and must be the last action of the queue.
/// Conditions (3B.4 PR 3, SPRINT_3B4 C6, C8) change the AP and movement budgets, reject any plan while
/// they block every action (Stunned), and reject moves and abilities that move while they block moves (Rooted).
/// Channeling where the combatant starts (SPRINT_3M M16) changes the budgets too, and an ability that requires Channeling
/// needs the moves queued before it to end on a ley cell (M18 (e)).
/// </summary>
/// <remarks>
/// Checks only budgets, the loadout and the grid. Whether attack targets exist, are already
/// defeated or are on the right side is the caller's job (the Api knows; the resolver wastes such
/// actions). Range is checked at resolution, because positions change during the round.
/// </remarks>
public static class PlanValidator
{
    /// <summary>The same check on a blank map of this size (tests and callers with no walls).</summary>
    public static PlanCheck Validate(
        GridPosition? start,
        CombatProfile profile,
        IReadOnlyList<PlannedAction> queue,
        int gridWidth,
        int gridHeight,
        RulesConfig? config = null,
        IReadOnlyDictionary<string, int>? cooldowns = null,
        IReadOnlyDictionary<string, GridPosition>? positions = null,
        IReadOnlyList<ActiveCondition>? conditions = null,
        bool callOutAllowed = false) =>
        Validate(start, profile, queue, BattleMap.Open(Math.Max(1, gridWidth), Math.Max(1, gridHeight)),
            config, cooldowns, positions, conditions, callOutAllowed);

    /// <param name="map">The battlefield (SPRINT_3M M10): moves are measured along their paths around its walls, and
    /// a wall or walled-off target is rejected. Other combatants are ignored (they may move).</param>
    /// <param name="cooldowns">Abilities on cooldown at the start of this planning phase (id → rounds left).</param>
    /// <param name="positions">
    /// Where everyone stands at the start of planning, to estimate a move to a target (Charge). Without
    /// it (or for an unknown target) such a move is counted as zero cells.
    /// </param>
    /// <param name="conditions">The combatant's conditions at the start of this planning phase (3B.4): they set the
    /// effective budgets and what it can't do.</param>
    /// <param name="callOutAllowed">The encounter lets allies Call Out (3C.2, SPRINT_3C S2: "callout" intel sharing); without
    /// it a Call Out is rejected.</param>
    public static PlanCheck Validate(
        GridPosition? start,
        CombatProfile profile,
        IReadOnlyList<PlannedAction> queue,
        BattleMap map,
        RulesConfig? config = null,
        IReadOnlyDictionary<string, int>? cooldowns = null,
        IReadOnlyDictionary<string, GridPosition>? positions = null,
        IReadOnlyList<ActiveCondition>? conditions = null,
        bool callOutAllowed = false)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(queue);
        config ??= RulesConfig.Default;
        // Budgets also count Channeling where the combatant starts the round (SPRINT_3M M16): only standing combatants plan.
        conditions = Channeling.WithBudget(conditions ?? [], profile, start, map);
        profile = ConditionMath.EffectiveProfile(profile, conditions);

        if (queue.Count > 0 && ConditionMath.BlockingCondition(conditions, BlockKind.All) is { } stun)
            return new PlanCheck($"This combatant is {stun.Definition.Name} and can't act this round.", 0, 0);
        var root = ConditionMath.BlockingCondition(conditions, BlockKind.Move);

        int ap = 0, cells = 0;
        var position = start;
        var abilitiesQueued = new HashSet<string>();
        bool preparedQueued = false, escapeQueued = false;
        foreach (var action in queue)
        {
            if (preparedQueued)
                return new PlanCheck(PreparedNotLast, ap, cells);
            preparedQueued = action.Type == ActionType.Ability && profile.FindAbility(action.AbilityId) is { IsPrepared: true };

            if (escapeQueued)
                return new PlanCheck(EscapeNotLast, ap, cells);
            escapeQueued = action.Type == ActionType.Escape;
            if (escapeQueued && position is not { })
                return new PlanCheck("Current position not found.", ap, cells);
            if (escapeQueued && !map.IsEdge(position!.Value))
                return new PlanCheck(EscapeNeedsEdge(position.Value), ap, cells);

            if (action.Type == ActionType.Defend && config.Stamina is not null)
                return new PlanCheck(DefendNotUsed, ap, cells);

            if (action.Type == ActionType.CallOut && !callOutAllowed)
                return new PlanCheck(CallOutNotAllowed, ap, cells);

            if (action.Type == ActionType.Ability
                && CheckAbility(action, profile, cooldowns, abilitiesQueued) is { } abilityError)
                return new PlanCheck(abilityError, ap, cells);

            // SPRINT_3M M18 (e): an ability that needs Channeling needs its user on a ley cell where the moves queued
            // before it end.
            if (action.Type == ActionType.Ability && profile.FindAbility(action.AbilityId) is { RequiresChanneling: true } needsLey
                && (position is not { } here || map.LeyAt(here) is null))
                return new PlanCheck(NeedsLeyPoint(needsLey.Name), ap, cells);

            if (root is not null
                && (action.Type is ActionType.Move or ActionType.Disengage || profile.FindAbility(action.AbilityId) is { Move: not null }))
                return new PlanCheck($"This combatant is {root.Definition.Name} and can't move.", ap, cells);

            ap += config.ApCost(action, profile);
            if (ap > profile.MaxAp)
                return new PlanCheck($"Not enough AP: this plan costs {ApCost(queue, profile, config)} AP but only {profile.MaxAp} AP are available.", ap, cells);

            if (action.Type == ActionType.Ability && profile.FindAbility(action.AbilityId) is { Move: { } move } moving)
            {
                if (CheckAbilityMove(action, moving, move, profile, ref position, ref cells, map, config, positions)
                    is { } moveError)
                    return new PlanCheck(moveError, ap, cells);
                continue;
            }

            // A Disengage is a move for the budget and the route (SPRINT_3B6 X4).
            if (action.Type is not (ActionType.Move or ActionType.Disengage)) continue;

            if (action.TargetCell is not { } target)
                return new PlanCheck("Move action requires a target cell.", ap, cells);
            if (!map.InBounds(target))
                return new PlanCheck(OutOfBounds(map), ap, cells);
            if (position is not { } from)
                return new PlanCheck("Current position not found.", ap, cells);
            if (Pathfinder.Cost(map, from, target) is not { } cost)
                return new PlanCheck(CantReach(target), ap, cells);

            if (cells + cost > profile.MovementRange)
                return new PlanCheck(OverBudget(target, cost, profile.MovementRange - cells), ap, cells + cost);
            cells += cost;
            position = target;
        }

        return new PlanCheck(null, ap, cells);
    }

    private static string OutOfBounds(BattleMap map) =>
        $"Target cell is out of bounds (0–{map.Width - 1}, 0–{map.Height - 1}).";

    /// <summary>
    /// SPRINT_3M M20: a move whose path costs more movement points than are left this round (all moves share
    /// <see cref="CombatProfile.MovementRange"/> points).
    /// </summary>
    public static string OverBudget(GridPosition cell, int cost, int left) =>
        $"({cell.X}, {cell.Y}) costs {cost} movement; you have {Math.Max(0, left)} left.";

    /// <summary>SPRINT_3M M20: an ability move (Dash) whose path costs more than its <see cref="MoveEffect.MaxCells"/> points.</summary>
    public static string AbilityOverBudget(string abilityName, int max, GridPosition cell, int cost) =>
        $"{abilityName} moves at most {max} movement; ({cell.X}, {cell.Y}) costs {cost}.";

    /// <summary>SPRINT_3M M10: a cell that blocks movement, or one the map walls off from where the move starts.</summary>
    public static string CantReach(GridPosition cell) => $"Can't reach ({cell.X}, {cell.Y}) from here.";

    /// <summary>SPRINT_3M M18: an ability that requires Channeling, planned where its user wouldn't be on a ley cell.</summary>
    public static string NeedsLeyPoint(string abilityName) => $"{abilityName} needs its user on a ley point";

    /// <summary>SPRINT_3C S2: Call Out planned in an encounter whose allies share sight anyway (or with no fog).</summary>
    public const string CallOutNotAllowed = "Call Out isn't used in this encounter.";

    /// <summary>SPRINT_STAMINA_PROTOTYPE T8: AP held back restores stamina instead.</summary>
    public const string DefendNotUsed = "Defend isn't used with stamina rules.";

    /// <summary>SPRINT_H2_2 E3: nothing happens after you've left.</summary>
    public const string EscapeNotLast = "Escape must be the last action in the queue.";

    /// <summary>SPRINT_H2_2 E3: Escape planned where the moves queued before it don't end on the map's edge.</summary>
    public static string EscapeNeedsEdge(GridPosition cell) => $"Escape needs an edge cell: ({cell.X}, {cell.Y}) isn't one.";

    /// <summary>The X7 rule's message (SPRINT_3B6): nothing can follow a prepared reaction.</summary>
    public const string PreparedNotLast = "A prepared reaction must be the last action in the queue.";

    /// <summary>
    /// An ability's move effect (ABILITIES.md A7). A move to a cell must be reachable on the map and its path must cost
    /// at most the effect's <see cref="MoveEffect.MaxCells"/> movement points (M20) from where the earlier moves end. A
    /// move to a target is estimated from the target's position at the start of planning: along the map's path toward it
    /// until in melee reach, stopping before a step the cap (<see cref="MoveEffect.MaxCells"/> and the points left) can't
    /// pay for (the resolver caps it the same way, so it's never rejected for distance). Budget moves add their points
    /// to the round's total; a cell move that would go over it is rejected, like a plain move.
    /// </summary>
    private static string? CheckAbilityMove(
        PlannedAction action, AbilityDefinition ability, MoveEffect move, CombatProfile profile,
        ref GridPosition? position, ref int cells, BattleMap map, RulesConfig config,
        IReadOnlyDictionary<string, GridPosition>? positions)
    {
        if (position is not { } from)
            return "Current position not found.";

        int steps;
        GridPosition end;
        if (move.To == MoveTo.Cell)
        {
            if (action.TargetCell is not { } target)
                return $"{ability.Name} needs a target cell.";
            if (!map.InBounds(target))
                return OutOfBounds(map);
            if (Pathfinder.Cost(map, from, target) is not { } cost)
                return CantReach(target);
            steps = cost;
            if (steps > move.MaxCells)
                return AbilityOverBudget(ability.Name, move.MaxCells, target, cost);
            if (move.UsesMovementBudget && cells + steps > profile.MovementRange)
                return OverBudget(target, cost, profile.MovementRange - cells);
            end = target;
        }
        else
        {
            if (action.TargetCombatantId is not { } targetId || positions?.TryGetValue(targetId, out var targetAt) != true)
                return null;
            int cap = move.MaxCells;
            if (move.UsesMovementBudget) cap = Math.Min(cap, Math.Max(0, profile.MovementRange - cells));
            // Along the map's path to the target, until in reach (on an open map: distance − reach), stopping before a
            // step the cap can't pay for.
            var path = Pathfinder.Path(map, from, targetAt) ?? [from];
            int toReach = path.FindIndex(c => Elevation.InMeleeReach(map, c, targetAt, config.MeleeReach)); // heights count (M21 #7)
            int last = toReach < 0 ? 0 : toReach, at = 0;
            steps = 0;
            while (at < last)
            {
                int step = Pathfinder.StepCost(map, path[at], path[at + 1]);
                if (steps + step > cap) break;
                steps += step;
                at++;
            }
            end = path[at];
        }

        if (move.UsesMovementBudget) cells += steps;
        position = end;
        return null;
    }

    /// <summary>Loadout, cooldown, once-per-queue and target-shape checks for one ability entry.</summary>
    private static string? CheckAbility(
        PlannedAction action, CombatProfile profile, IReadOnlyDictionary<string, int>? cooldowns, HashSet<string> queued)
    {
        var ability = profile.FindAbility(action.AbilityId);
        if (ability is null)
            return $"This combatant doesn't have the ability '{action.AbilityId}'.";
        if (ability.Activation == AbilityActivation.Passive || (ability.IsPrepared && ability.Trigger is null))
            return $"{ability.Name} can't be queued.";

        int left = cooldowns?.GetValueOrDefault(ability.Id) ?? 0;
        if (left > 0)
            return $"{ability.Name} is on cooldown for {left} more {(left == 1 ? "round" : "rounds")}.";
        if (ability.Cooldown > 0 && !queued.Add(ability.Id))
            return $"{ability.Name} can only be used once per round.";

        bool hasOne = !string.IsNullOrEmpty(action.TargetCombatantId);
        int listed = action.TargetCombatantIds?.Count ?? 0;
        if (action.TargetCell is not null && !ability.NeedsCell)
            return $"{ability.Name} doesn't take a target cell.";
        return ability.Targeting.Kind switch
        {
            TargetKind.Combatant when !hasOne || listed > 0 => $"{ability.Name} needs one target.",
            TargetKind.Self or TargetKind.Auto or TargetKind.Trigger when hasOne || listed > 0 => $"{ability.Name} doesn't take a target.",
            TargetKind.Combatants when hasOne || listed == 0
                => $"{ability.Name} needs between 1 and {ability.Targeting.Count ?? 1} targets.",
            TargetKind.Combatants when listed > (ability.Targeting.Count ?? 1)
                => $"{ability.Name} can target at most {ability.Targeting.Count ?? 1}.",
            TargetKind.Combatants when action.TargetCombatantIds!.Distinct().Count() != listed
                => $"{ability.Name} can't target the same combatant twice.",
            TargetKind.Cell => $"{ability.Name} targets a cell, which isn't supported yet.",
            _ => null,
        };
    }

    /// <summary>Total AP cost of a queue.</summary>
    public static int ApCost(IReadOnlyList<PlannedAction> queue, CombatProfile profile, RulesConfig? config = null)
    {
        config ??= RulesConfig.Default;
        return queue.Sum(a => config.ApCost(a, profile));
    }

    /// <summary>How many actions from the front of <paramref name="queue"/> fit within <paramref name="profile"/>'s MaxAp.</summary>
    public static int AffordableCount(IReadOnlyList<PlannedAction> queue, CombatProfile profile, RulesConfig? config = null)
    {
        config ??= RulesConfig.Default;
        int ap = 0;
        for (int i = 0; i < queue.Count; i++)
        {
            ap += config.ApCost(queue[i], profile);
            if (ap > profile.MaxAp) return i;
        }
        return queue.Count;
    }
}
