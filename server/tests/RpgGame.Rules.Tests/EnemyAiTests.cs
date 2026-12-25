using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

public class EnemyAiTests
{
    private static CombatantState C(string id, int x, int y, int hp = 20, bool defeated = false, int move = 6, int ap = CombatProfile.DefaultMaxAp) =>
        new(id, id, hp, CombatProfile.Default with { MovementRange = move, MaxAp = ap }, new GridPosition(x, y), defeated ? CombatantStatus.Dead : CombatantStatus.Standing);

    private static PlannedAction[] Q(params PlannedAction[] queue) => queue;

    /// <summary>Ids starting with "g" are goblins (enemy team, AI-controlled); everyone else is the party.</summary>
    private static Dictionary<string, IReadOnlyList<PlannedAction>> Plan(params CombatantState[] combatants)
    {
        var state = new EncounterState(20, 20, combatants);
        var teams = combatants.ToDictionary(c => c.Id, c => c.Id.StartsWith('g') ? "enemy" : "party");
        var ai = combatants.Where(c => c.Id.StartsWith('g')).Select(c => c.Id).ToList();
        return EnemyAi.PlanRound(state, teams, ai);
    }

    private static CombatantState OffMap(string id) => new(id, id, 20, CombatProfile.Default, null);

    [Fact]
    public void AiWithNoMapPosition_Defends()
    {
        var plans = Plan(C("hero", 0, 1), OffMap("g1"));
        Assert.Equal(Q(PlannedAction.Defend()), plans["g1"]);
    }

    [Fact]
    public void EnemyWithNoMapPosition_IsNotTargeted()
    {
        // The off-map hero would be "at (0,0)", adjacent, under the old rule; the AI goes for the real one.
        var plans = Plan(OffMap("ghost"), C("hero", 5, 1), C("g1", 1, 1));
        Assert.Equal(Q(PlannedAction.Move(4, 1), PlannedAction.Melee("hero")), plans["g1"]);
    }

    [Fact]
    public void AdjacentEnemy_IsAttackedInMelee_AsOftenAsApAllows()
    {
        // 4 AP, melee costs 2.
        var plans = Plan(C("hero", 5, 5), C("g1", 5, 6));
        Assert.Equal(Q(PlannedAction.Melee("hero"), PlannedAction.Melee("hero")), plans["g1"]);
    }

    [Fact]
    public void DiagonalNeighbour_CountsAsAdjacent()
    {
        var plans = Plan(C("hero", 5, 5), C("g1", 6, 6));
        Assert.Equal(ActionType.MeleeAttack, plans["g1"][0].Type);
    }

    [Fact]
    public void EnemyWithinMoveRange_MovesToClosestFreeCellNextToIt()
    {
        // Goblin at (5,10), hero at (5,5): closest neighbour of the hero is (5,6), 4 cells away.
        var plans = Plan(C("hero", 5, 5), C("g1", 5, 10));
        Assert.Equal(Q(PlannedAction.Move(5, 6), PlannedAction.Melee("hero")), plans["g1"]);
    }

    [Fact]
    public void EnemyBeyondMoveRange_MovesTheFullRangeAlongThePath()
    {
        // Players start on row 0, monsters on row 19: 19 rows apart, range 6.
        var plans = Plan(C("hero", 0, 0), C("g1", 0, 19));
        Assert.Equal(Q(PlannedAction.Move(0, 13)), plans["g1"]);
    }

    [Fact]
    public void TwoGoblins_DoNotPickTheSameCell()
    {
        var plans = Plan(C("hero", 5, 5), C("g1", 5, 9), C("g2", 6, 9));
        Assert.Equal(PlannedAction.Move(5, 6), plans["g1"][0]);
        var second = plans["g2"][0];
        Assert.Equal(ActionType.Move, second.Type);
        Assert.NotEqual(new GridPosition(5, 6), second.TargetCell);
        Assert.Equal(1, second.TargetCell!.Value.ChebyshevDistanceTo(new GridPosition(5, 5)));
    }

    [Fact]
    public void OccupiedCells_AreAvoided_IncludingDefeatedBodies()
    {
        // (5,6) holds a defeated ally; the goblin picks the next-closest free neighbour.
        var plans = Plan(C("hero", 5, 5), C("corpse", 5, 6, defeated: true), C("g1", 5, 9));
        var move = plans["g1"][0];
        Assert.Equal(ActionType.Move, move.Type);
        Assert.NotEqual(new GridPosition(5, 6), move.TargetCell);
        Assert.Equal(1, move.TargetCell!.Value.ChebyshevDistanceTo(new GridPosition(5, 5)));
    }

    [Fact]
    public void BlockedCellAtFullRange_StepsAroundIt()
    {
        // Far target; (0,13) holds a defeated body, so take the next cell just as close to the hero.
        var plans = Plan(C("hero", 0, 0), C("rock", 0, 13, defeated: true), C("g1", 0, 19));
        Assert.Equal(Q(PlannedAction.Move(1, 13)), plans["g1"]);
    }

    [Fact]
    public void PathThroughABody_IsAvoided()
    {
        // Straight up would walk through the body at (0,16). Since 3M PR 2 the walk is a path around it (without cutting
        // its corner), so the goblin still reaches (0,13), the cell closest to the hero, in its 6 cells.
        var combatants = new[] { C("hero", 0, 0), C("rock", 0, 16, defeated: true), C("g1", 0, 19) };
        var plans = Plan(combatants);
        Assert.Equal(Q(PlannedAction.Move(0, 13)), plans["g1"]);

        var state = new EncounterState(20, 20,
            combatants.Select(c => c with { Team = c.Id.StartsWith('g') ? "enemy" : "party" }).ToList());
        var walk = RoundResolver.Resolve(state, plans, new ScriptedDice([])).Ticks[0].Movements.Single();
        Assert.DoesNotContain(new GridPosition(0, 16), walk.Path);
        Assert.Equal(new GridPosition(0, 13), walk.FinalPosition);
    }

    [Fact]
    public void TwoGoblinsSideBySide_DoNotCollideOnTheWay()
    {
        // The spawn layout: goblins on row 19 next to each other, hero far away on row 0. Walking
        // straight would have g2 step diagonally into g1's first cell, and equal Speed stops both.
        var plans = Plan(C("hero", 0, 0), C("g1", 0, 19), C("g2", 1, 19));
        Assert.Equal(Q(PlannedAction.Move(0, 13)), plans["g1"]);
        Assert.Equal(Q(PlannedAction.Move(1, 13)), plans["g2"]);

        var state = new EncounterState(20, 20, [C("hero", 0, 0), C("g1", 0, 19), C("g2", 1, 19)]);
        var outcome = RoundResolver.Resolve(state, plans, new ScriptedDice([]));
        Assert.All(outcome.Ticks[0].Movements, m => Assert.False(m.WasBlocked));
    }

    [Fact]
    public void NoCloserCell_DefendsInsteadOfWandering()
    {
        // Every cell next to the hero is taken by a body; the goblin is already 2 away, so no move
        // gets it closer. It holds its ground rather than walking off.
        var ring = new[] { (4, 4), (5, 4), (6, 4), (4, 5), (6, 5), (4, 6), (5, 6), (6, 6) }
            .Select((p, i) => C($"body{i}", p.Item1, p.Item2, defeated: true));
        var plans = Plan([C("hero", 5, 5), .. ring, C("g1", 5, 7)]);
        Assert.Equal(Q(PlannedAction.Defend()), plans["g1"]);
    }

    [Fact]
    public void TargetsNearestLivingEnemy_IgnoringDefeatedEnemiesAndAllies()
    {
        var plans = Plan(
            C("downed", 5, 6, defeated: true),
            C("far", 5, 0),
            C("g1", 5, 7),
            C("g2", 5, 8));
        // g1 ignores the defeated hero next to it and the goblin behind it, and heads for "far". Since 3M PR 5 a body
        // costs +1 to cross and no longer stops corner cutting (M20), so it steps diagonally round the body at (5,6)
        // for nothing extra, reaches (5,1) next to "far" and attacks.
        Assert.Equal(Q(PlannedAction.Move(5, 1), PlannedAction.Melee("far")), plans["g1"]);
    }

    [Fact]
    public void Tie_GoesToLowestHp()
    {
        var plans = Plan(C("healthy", 4, 5, hp: 20), C("wounded", 6, 5, hp: 3), C("g1", 5, 5));
        Assert.Equal(PlannedAction.Melee("wounded"), plans["g1"][0]);
    }

    [Fact]
    public void NoLivingEnemies_Defends()
    {
        var plans = Plan(C("hero", 5, 5, defeated: true), C("g1", 0, 0));
        Assert.Equal(Q(PlannedAction.Defend()), plans["g1"]);
    }

    [Fact]
    public void DefeatedAi_GetsNoPlan()
    {
        var plans = Plan(C("hero", 5, 5), C("g1", 5, 6, defeated: true));
        Assert.Empty(plans);
    }

    [Fact]
    public void SameInput_SamePlans()
    {
        CombatantState[] combatants = [C("a", 3, 2), C("b", 9, 1), C("g1", 4, 15), C("g2", 8, 17), C("g3", 12, 19)];
        var first = Plan(combatants);
        var second = Plan(combatants);
        Assert.Equal(first.Keys, second.Keys);
        foreach (var id in first.Keys) Assert.Equal(first[id], second[id]);
    }

    [Fact]
    public void DoesNotMutateInput()
    {
        CombatantState[] combatants = [C("hero", 0, 0), C("g1", 0, 19)];
        var before = combatants.ToList();
        Plan(combatants);
        Assert.Equal(before, combatants);
    }

    [Fact]
    public void Ai_WalksOnlyItsOwnMovementRange()
    {
        var slow = Plan(C("hero", 10, 0), C("g1", 10, 15, move: 2));
        Assert.Equal(Q(PlannedAction.Move(10, 13)), slow["g1"]);

        var fast = Plan(C("hero", 10, 0), C("g1", 10, 15, move: 9));
        Assert.Equal(Q(PlannedAction.Move(10, 6)), fast["g1"]);
    }

    // ----- Action points (3B.2) -----

    [Theory]
    [InlineData(1, 0)] // can't afford a melee: defends
    [InlineData(2, 1)]
    [InlineData(5, 2)]
    [InlineData(6, 3)]
    public void AdjacentEnemy_MeleeCountFollowsMaxAp(int maxAp, int melees)
    {
        var plans = Plan(C("hero", 5, 5), C("g1", 5, 6, ap: maxAp));
        if (melees == 0)
            Assert.Equal(Q(PlannedAction.Defend()), plans["g1"]);
        else
            Assert.Equal(Enumerable.Repeat(PlannedAction.Melee("hero"), melees), plans["g1"]);
    }

    [Fact]
    public void WalkEndingInReach_IsFollowedByMeleesWithTheApLeft()
    {
        // 5 AP: move (1) + melee (2) + melee (2).
        var plans = Plan(C("hero", 5, 5), C("g1", 5, 10, ap: 5));
        Assert.Equal(Q(PlannedAction.Move(5, 6), PlannedAction.Melee("hero"), PlannedAction.Melee("hero")), plans["g1"]);
    }

    [Fact]
    public void EveryAiQueue_FitsItsBudget()
    {
        CombatantState[] combatants = [C("a", 3, 2), C("b", 9, 1), C("g1", 4, 3, ap: 3), C("g2", 8, 6, ap: 5), C("g3", 12, 19)];
        var state = new EncounterState(20, 20, combatants);
        foreach (var (id, queue) in Plan(combatants))
        {
            var self = combatants.Single(c => c.Id == id);
            Assert.True(PlanValidator.Validate(self.Position, self.Profile, queue, 20, 20).IsValid, id);
        }
    }

    [Fact]
    public void IgnoresDownedHeroes_AndGoesForTheStandingOne()
    {
        // The downed hero is adjacent, the standing one further off: the AI doesn't finish anyone off (3B.5).
        var downed = C("downedHero", 5, 6, hp: 0) with { Status = CombatantStatus.Downed, BleedoutRoundsLeft = 2 };
        var plans = Plan(C("goblin", 5, 5), downed, C("hero", 5, 9));

        Assert.DoesNotContain(plans["goblin"], a => a.TargetCombatantId == "downedHero");
        Assert.Equal(ActionType.Move, plans["goblin"][0].Type);
    }

    [Fact]
    public void StunnedAi_IsNotPlanned_AndStillBlocksItsCell()
    {
        var stun = new ActiveCondition(new ConditionDefinition("stunned", "Stunned", true, [], new Modifiers(Blocks: [BlockKind.All])), 0);
        var stunned = C("g1", 1, 0) with { Conditions = [stun] };
        var plans = Plan(C("hero", 0, 0), stunned, C("g2", 5, 0));
        Assert.False(plans.ContainsKey("g1"));
        Assert.True(plans.ContainsKey("g2"));
    }

    [Fact]
    public void AiAtZeroEffectiveAp_IsNotPlanned()
    {
        var drained = new ActiveCondition(new ConditionDefinition("drained", "Drained", true, [], new Modifiers(Ap: -4)), 0);
        var plans = Plan(C("hero", 0, 0), C("g1", 1, 0) with { Conditions = [drained] });
        Assert.False(plans.ContainsKey("g1"));
    }

    [Fact]
    public void SlowedAi_WalksOnlyItsReducedBudget()
    {
        var slowed = new ActiveCondition(new ConditionDefinition("slowed", "Slowed", true, [], new Modifiers(Movement: -2)), 0);
        var plans = Plan(C("hero", 0, 0), C("g1", 10, 0) with { Conditions = [slowed] });
        Assert.Equal(Q(PlannedAction.Move(6, 0)), plans["g1"]);
    }

    // ----- Opportunity attacks (3B.6, SPRINT_3B6 X15) -----

    /// <summary>
    /// The goblin goes after the hero, but a team-less bystander "x" (an enemy of everyone that the AI never targets)
    /// stands next to it, so the walk would step out of x's reach. With nearest-enemy targeting this is the only way
    /// an AI walk can leave a standing enemy's reach: anyone next to a cell of the walk is at least as near as the target.
    /// </summary>
    private static Dictionary<string, IReadOnlyList<PlannedAction>> PlanWithBystander(CombatantState bystander, int ap = 4, RulesConfig? config = null)
    {
        var state = new EncounterState(20, 20, [C("hero", 5, 9), C("g1", 5, 5, ap: ap), bystander]);
        var teams = new Dictionary<string, string> { ["hero"] = "party", ["g1"] = "enemy" };
        return EnemyAi.PlanRound(state, teams, ["g1"], config);
    }

    [Fact]
    public void WalkOutOfAnEnemysReach_Disengages_AndStillAttacksWithTheApLeft()
    {
        var plans = PlanWithBystander(C("x", 5, 4));
        Assert.Equal(Q(PlannedAction.Disengage(5, 8), PlannedAction.Melee("hero")), plans["g1"]);
    }

    [Fact]
    public void WalkOutOfAnEnemysReach_WithoutApForDisengage_FightsTheAdjacentEnemyInstead()
    {
        var plans = PlanWithBystander(C("x", 5, 4), ap: 2, config: RulesConfig.Default with { DisengageApCost = 3 });
        Assert.Equal(Q(PlannedAction.Melee("x")), plans["g1"]);
    }

    [Fact]
    public void WalkPastAnEnemyThatMakesNoOpportunityAttacks_IsAPlainMove()
    {
        var dummy = C("x", 5, 4) with { Profile = CombatProfile.Default with { OpportunityAttacks = false } };
        var plans = PlanWithBystander(dummy);
        Assert.Equal(Q(PlannedAction.Move(5, 8), PlannedAction.Melee("hero")), plans["g1"]);
    }

    [Fact]
    public void ChargeThatWouldProvoke_IsNotUsed_TheWalkDisengagesInstead()
    {
        var charge = new AbilityDefinition("charge", "Charge", 3, 2, ["melee"],
            new Targeting(TargetKind.Combatant, TargetFilter.Enemy, 6),
            [new MoveEffect(MoveTo.Target, 6), new AttackEffect(AttackKind.Melee, DamageSpec.Weapon)]);
        var g1 = C("g1", 5, 5) with { Profile = CombatProfile.Default with { Abilities = [charge] } };
        var state = new EncounterState(20, 20, [C("hero", 5, 9), g1, C("x", 5, 4)]);
        var plans = EnemyAi.PlanRound(state, new Dictionary<string, string> { ["hero"] = "party", ["g1"] = "enemy" }, ["g1"]);
        Assert.Equal(Q(PlannedAction.Disengage(5, 8), PlannedAction.Melee("hero")), plans["g1"]);
    }

    [Fact]
    public void ResolvedDisengage_DrawsNoOpportunityAttack()
    {
        var state = new EncounterState(20, 20, [C("hero", 5, 9), C("g1", 5, 5), C("x", 5, 4)]);
        var plans = PlanWithBystander(C("x", 5, 4));
        var outcome = RoundResolver.Resolve(state, plans, new ScriptedDice(15, 3));
        Assert.Empty(outcome.Ticks.SelectMany(t => t.Reactions));
        Assert.Equal(17, outcome.Next.Combatants.Single(c => c.Id == "hero").Hp);
    }

    [Fact]
    public void LargeMapWithWalls_PlansQuickly()
    {
        // SPRINT_3M Risks: the AI runs the pathfinder for every candidate cell; measure it on a 60×60 map with walls.
        var rows = Enumerable.Range(0, 60).Select(y => y % 8 == 4 ? new string('#', 50) + new string('.', 10) : new string('.', 60)).ToList();
        var goblins = Enumerable.Range(0, 10).Select(i => C($"g{i}", 5 + i * 4, 58)).ToList();
        var heroes = new[] { C("hero1", 2, 1), C("hero2", 30, 1), C("hero3", 57, 2) };
        var all = heroes.Concat(goblins).ToList();
        var state = new EncounterState(BattleMap.Parse(rows), all);
        var teams = all.ToDictionary(c => c.Id, c => c.Id.StartsWith('g') ? "enemy" : "party");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var plans = EnemyAi.PlanRound(state, teams, goblins.Select(g => g.Id).ToList());
        sw.Stop();

        Assert.Equal(10, plans.Count);
        Assert.All(plans.Values, q => Assert.Equal(ActionType.Move, q[0].Type));
        Assert.True(sw.ElapsedMilliseconds < 1500, $"10 AI plans on 60×60 took {sw.ElapsedMilliseconds} ms");
    }

    // ----- Stamina rules (SPRINT_STAMINA_PROTOTYPE P7) -----

    [Theory]
    [InlineData(null, 2)] // full: swings as often as its AP allows
    [InlineData(5, 2)] // above half of 8
    [InlineData(4, 1)] // half: one attack, the rest is a breather
    [InlineData(3, 0)] // one attack would leave it Winded: rests
    [InlineData(-1, 0)]
    public void WithStaminaRules_ItPacesItself(int? stamina, int attacks)
    {
        var goblin = C("g1", 5, 6);
        goblin = goblin with { Stamina = stamina, Profile = goblin.Profile with { Stamina = new StaminaProfile(8, 12) } };
        var hero = C("hero", 5, 5);
        var plans = EnemyAi.PlanRound(new EncounterState(20, 20, [hero, goblin]),
            new Dictionary<string, string> { ["hero"] = "party", ["g1"] = "enemy" }, ["g1"],
            RulesConfig.Default with { Stamina = StaminaRules.Default });
        Assert.Equal(Enumerable.Repeat(PlannedAction.Melee("hero"), attacks), plans["g1"]);
    }

    [Fact]
    public void WithStaminaRules_ItRestsInsteadOfDefending()
    {
        var plans = EnemyAi.PlanRound(new EncounterState(20, 20, [C("hero", 0, 1), OffMap("g1")]),
            new Dictionary<string, string> { ["hero"] = "party", ["g1"] = "enemy" }, ["g1"],
            RulesConfig.Default with { Stamina = StaminaRules.Default });
        Assert.Empty(plans["g1"]);
    }
}
