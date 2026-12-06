using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

/// <summary>Call Out (3C.2, SPRINT_3C S2): the caller's sight at the tick's Attack-phase moment, reported in the Effects phase.</summary>
public class CallOutTests
{
    private static CombatantState Hero(string id, int x, int y, int vision = 6) =>
        new(id, id, 20, CombatProfile.Default with { VisionRange = vision, CanBeDowned = true }, new GridPosition(x, y)) { Team = "party" };

    private static CombatantState Goblin(string id, int x, int y, int hp = 10, bool downs = false) =>
        new(id, id, hp, CombatProfile.Default with { CanBeDowned = downs }, new GridPosition(x, y)) { Team = "enemy" };

    private static RoundOutcome Play(EncounterState state, Dictionary<string, IReadOnlyList<PlannedAction>> plans, params int[] dice)
    {
        var scripted = new ScriptedDice(dice);
        var outcome = RoundResolver.Resolve(state, plans, scripted);
        Assert.Equal(0, scripted.Remaining);
        return outcome;
    }

    [Fact]
    public void CallOut_ReportsEnemiesInSight_NotAlliesOrEnemiesOutOfRange()
    {
        var state = new EncounterState(20, 3,
            [Hero("scout", 0, 1), Hero("ally", 1, 1), Goblin("near", 5, 1), Goblin("far", 12, 1)]);
        var outcome = Play(state, new() { ["scout"] = [PlannedAction.CallOut()] });

        var call = Assert.Single(outcome.Ticks[0].CallOuts);
        Assert.Equal("scout", call.CallerId);
        var reported = Assert.Single(call.Reported);
        Assert.Equal(new ReportedEnemy("near", new GridPosition(5, 1), CombatantStatus.Standing), reported);
        // It changes nothing else.
        Assert.Equal(state.Combatants.Select(c => (c.Id, c.Hp, c.Position)), outcome.Next.Combatants.Select(c => (c.Id, c.Hp, c.Position)));
    }

    [Fact]
    public void CallOut_SeesFromWhereEveryoneStandsAfterTheTicksMovement()
    {
        var state = new EncounterState(20, 3, [Hero("scout", 0, 1, vision: 4), Goblin("gob", 9, 1)]);
        // The Goblin walks into range in the same tick the Scout calls out.
        var outcome = Play(state, new() { ["scout"] = [PlannedAction.CallOut()], ["gob"] = [PlannedAction.Move(4, 1)] });

        Assert.Equal([new ReportedEnemy("gob", new GridPosition(4, 1), CombatantStatus.Standing)], outcome.Ticks[0].CallOuts[0].Reported);
    }

    [Fact]
    public void CallOut_ReportsStatusesBeforeTheTicksAttacks_AndSkipsTheDead()
    {
        var state = new EncounterState(20, 3,
            [Hero("scout", 0, 1), Hero("archer", 0, 2), Goblin("gob", 3, 1, hp: 2), Goblin("corpse", 4, 1) with { Status = CombatantStatus.Dead, Hp = 0 }]);
        // The Archer kills the Goblin in the tick's Attack phase; the Scout's call (that tick's Attack-phase moment) still
        // sees it standing.
        var outcome = Play(state,
            new() { ["scout"] = [PlannedAction.CallOut()], ["archer"] = [PlannedAction.Ranged("gob")] }, 20, 6);

        Assert.Equal([new ReportedEnemy("gob", new GridPosition(3, 1), CombatantStatus.Standing)], outcome.Ticks[0].CallOuts[0].Reported);
        Assert.Equal(CombatantStatus.Dead, outcome.Next.Combatants.Single(c => c.Id == "gob").Status);
    }

    [Fact]
    public void CallOut_WithNothingInSight_ReportsNothing()
    {
        var state = new EncounterState(20, 3, [Hero("scout", 0, 1, vision: 2), Goblin("gob", 9, 1)]);
        var outcome = Play(state, new() { ["scout"] = [PlannedAction.CallOut()] });

        Assert.Empty(Assert.Single(outcome.Ticks[0].CallOuts).Reported);
    }

    [Fact]
    public void CallOut_CostsOneAp_AndIsRefusedUnlessAllowed()
    {
        var profile = CombatProfile.Default;
        Assert.Equal(1, RulesConfig.Default.ApCost(ActionType.CallOut));
        Assert.Equal(PlanValidator.CallOutNotAllowed,
            PlanValidator.Validate(new GridPosition(0, 0), profile, [PlannedAction.CallOut()], 20, 20).Error);
        var check = PlanValidator.Validate(new GridPosition(0, 0), profile, [PlannedAction.CallOut(), PlannedAction.Defend()], 20, 20,
            callOutAllowed: true);
        Assert.Null(check.Error);
        Assert.Equal(2, check.ApSpent);
    }
}
