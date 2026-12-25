using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

/// <summary>Escape (SPRINT_H2_2 E1–E4): off the map from an edge cell, at the end of the tick's Effects phase.</summary>
public class EscapeTests
{
    private static CombatantState Hero(string id, int x, int y, params ActiveCondition[] conditions) =>
        new(id, id, 20, CombatProfile.Default with { CanBeDowned = true }, new GridPosition(x, y)) { Team = "party", Conditions = conditions };

    private static CombatantState Goblin(string id, int x, int y) =>
        new(id, id, 10, CombatProfile.Default, new GridPosition(x, y)) { Team = "enemy" };

    private static ActiveCondition Block(string id, BlockKind kind) =>
        new(new ConditionDefinition(id, id, true, [], new Modifiers(Blocks: [kind])), 1, "x");

    private static RoundOutcome Play(EncounterState state, Dictionary<string, IReadOnlyList<PlannedAction>> plans, params int[] dice)
    {
        var scripted = new ScriptedDice(dice);
        var outcome = RoundResolver.Resolve(state, plans, scripted);
        Assert.Equal(0, scripted.Remaining);
        return outcome;
    }

    private static CombatantState After(RoundOutcome o, string id) => o.Next.Combatants.Single(c => c.Id == id);

    [Fact]
    public void Escaping_TakesTheCombatantOffTheMap_WithoutCountingAsAFall()
    {
        var state = new EncounterState(20, 20, [Hero("h", 0, 5, Block("rooted", BlockKind.Move)) with { Hidden = true }, Goblin("g", 10, 5)]);
        var outcome = Play(state, new() { ["h"] = [PlannedAction.Escape()] });

        Assert.Equal([new EscapeOutcome("h")], outcome.Ticks[0].Escapes);
        var h = After(outcome, "h");
        Assert.Equal((CombatantStatus.Escaped, null, 20, false), (h.Status, h.Position, h.Hp, h.Hidden));
        Assert.Empty(h.Conditions);
        Assert.Empty(outcome.DefeatedThisRound);
        Assert.Equal(0, BattleStats.OfRound(state, outcome)["h"].Falls);
    }

    [Fact]
    public void AStunnedCombatant_DoesntEscape()
    {
        var state = new EncounterState(20, 20, [Hero("h", 0, 5, Block("stunned", BlockKind.All)), Goblin("g", 10, 5)]);
        var outcome = Play(state, new() { ["h"] = [PlannedAction.Escape()] });
        Assert.All(outcome.Ticks, t => Assert.Empty(t.Escapes));
        Assert.Equal(CombatantStatus.Standing, After(outcome, "h").Status);
    }

    [Fact]
    public void AMoveBlockedShortOfTheEdge_WastesTheEscape()
    {
        // An enemy steps onto the edge cell in the same tick; it's planned first, so it wins the cell.
        var state = new EncounterState(20, 20, [Goblin("g", 0, 4), Hero("h", 1, 5)]);
        var outcome = Play(state, new()
        {
            ["g"] = [PlannedAction.Disengage(0, 5)],
            ["h"] = [PlannedAction.Disengage(0, 5), PlannedAction.Escape()],
        });
        Assert.Equal([new EscapeOutcome("h", WastedReason.NotOnEdge)], outcome.Ticks[1].Escapes);
        Assert.Equal(new GridPosition(1, 5), After(outcome, "h").Position);
    }

    [Fact]
    public void SomeoneWhoFellInAnEarlierTick_ReportsNoEscape()
    {
        var state = new EncounterState(20, 20, [Hero("h", 0, 5) with { Hp = 2 }, Goblin("g", 1, 5)]);
        var outcome = Play(state, new()
        {
            ["h"] = [PlannedAction.Defend(), PlannedAction.Escape()],
            ["g"] = [PlannedAction.Melee("h")],
        }, 19, 5);
        Assert.Equal(CombatantStatus.Downed, After(outcome, "h").Status);
        Assert.All(outcome.Ticks, t => Assert.Empty(t.Escapes));
    }

    [Fact]
    public void TheCellIsFree_AndTheEscaperUnseen_FromTheNextTick()
    {
        var state = new EncounterState(20, 20, [Hero("h", 0, 5), Hero("ally", 5, 5), Goblin("g", 1, 5)]);
        var outcome = Play(state, new()
        {
            ["h"] = [PlannedAction.Escape()],
            ["g"] = [PlannedAction.Defend(), PlannedAction.Move(0, 5)],
        });
        Assert.Equal(new GridPosition(0, 5), After(outcome, "g").Position);
        var sightings = RoundSightings.Build(state, outcome);
        Assert.True(sightings.Seen(["g"], "h", Moment.Attack(0)));
        Assert.False(sightings.Seen(["g"], "h", Moment.TickStart(1)));
        Assert.False(sightings.Seen(["g"], "h", Moment.EndOfRound));
    }

    [Fact]
    public void AHealOrAStabilizeForSomeoneGone_IsWastedAsEscaped()
    {
        var mend = new AbilityDefinition("mend", "Mend", 2, 0, [], new Targeting(TargetKind.Combatant, TargetFilter.Ally, 6),
            [new HealEffect(new DamageDie(8))]);
        var healer = Hero("m", 3, 5);
        healer = healer with { Profile = healer.Profile with { Abilities = [mend] } };
        var state = new EncounterState(20, 20, [Hero("h", 0, 5), healer, Hero("s", 1, 5), Goblin("g", 15, 5)]);
        var outcome = Play(state, new()
        {
            ["h"] = [PlannedAction.Escape()],
            ["m"] = [PlannedAction.Defend(), PlannedAction.Ability("mend", "h")],
            ["s"] = [PlannedAction.Defend(), PlannedAction.Stabilize("h")],
        });
        Assert.Equal(WastedReason.TargetEscaped, outcome.Ticks[1].Heals.Single().WastedReason);
        Assert.Equal(WastedReason.TargetEscaped, outcome.Ticks[1].Effects.Single(e => e.Type == EffectType.Stabilize).WastedReason);
    }

    [Fact]
    public void AnEscapedCombatant_StaysGone_AndTheAiIgnoresIt()
    {
        var state = new EncounterState(20, 20, [Hero("h", 0, 5) with { Position = null, Status = CombatantStatus.Escaped }, Hero("ally", 9, 5), Goblin("g", 5, 5)]);
        var plans = EnemyAi.PlanRound(state, new Dictionary<string, string> { ["h"] = "party", ["ally"] = "party", ["g"] = "enemy" }, ["g"], RulesConfig.Default);
        Assert.DoesNotContain(plans["g"], a => a.TargetCombatantId == "h");
        var outcome = Play(state, new() { ["h"] = [PlannedAction.Move(1, 5)] });
        Assert.Equal((CombatantStatus.Escaped, null), (After(outcome, "h").Status, After(outcome, "h").Position));
    }
}
