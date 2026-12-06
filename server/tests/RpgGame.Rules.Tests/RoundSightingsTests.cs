using RpgGame.Rules;

namespace RpgGame.Rules.Tests;

/// <summary>
/// Who saw whom during a round (SPRINT_3C V6): <see cref="RoundSightings"/> rebuilds everyone's cell and status at each
/// moment from a resolved round.
/// </summary>
public class RoundSightingsTests
{
    private static CombatantState Hero(string id, int x, int y, int vision, int hp = 20) =>
        new(id, id, hp, CombatProfile.Default with { VisionRange = vision, CanBeDowned = true }, new GridPosition(x, y)) { Team = "party" };

    private static CombatantState Goblin(string id, int x, int y, int ranged = 0) =>
        new(id, id, 10, CombatProfile.Default with { RangedAccuracy = ranged }, new GridPosition(x, y)) { Team = "enemy" };

    private static (RoundSightings Sightings, RoundOutcome Outcome) Play(
        EncounterState state, Dictionary<string, IReadOnlyList<PlannedAction>> plans, params int[] dice)
    {
        var scripted = new ScriptedDice(dice);
        var outcome = RoundResolver.Resolve(state, plans, scripted);
        Assert.Equal(0, scripted.Remaining);
        return (RoundSightings.Build(state, outcome), outcome);
    }

    private static bool[] SeenAtSteps(RoundSightings s, string viewer, string id, int tick = 0) =>
        Enumerable.Range(0, s.StepsIn(tick) + 1).Select(step => s.Seen([viewer], id, Moment.AtStep(tick, step))).ToArray();

    [Fact]
    public void EnemyWalkingIntoView_IsSeenFromTheStepItEntersRange()
    {
        var state = new EncounterState(20, 3, [Hero("hero", 0, 1, vision: 4), Goblin("gob", 9, 1)]);
        var (s, _) = Play(state, new() { ["gob"] = [PlannedAction.Move(3, 1)] });

        Assert.Equal(6, s.StepsIn(0));
        // x = 9, 8, 7, 6, 5, 4, 3: within 4 of (0, 1) from x = 4.
        Assert.Equal([false, false, false, false, false, true, true], SeenAtSteps(s, "hero", "gob"));
        Assert.True(s.Seen(["hero"], "gob", Moment.Attack(0)));
        Assert.True(s.Seen(["hero"], "gob", Moment.EndOfRound));
        Assert.Equal(new GridPosition(5, 1), s.PositionAt("gob", Moment.AtStep(0, 4)));
    }

    [Fact]
    public void EnemyWalkingOutOfView_IsSeenOnlyUntilItLeaves()
    {
        var state = new EncounterState(20, 3, [Hero("hero", 0, 1, vision: 4), Goblin("gob", 3, 1)]);
        var (s, _) = Play(state, new() { ["gob"] = [PlannedAction.Move(9, 1)] });

        Assert.Equal([true, true, false, false, false, false, false], SeenAtSteps(s, "hero", "gob"));
        Assert.False(s.Seen(["hero"], "gob", Moment.Attack(0)));
        Assert.False(s.Seen(["hero"], "gob", Moment.EndOfRound));
    }

    [Fact]
    public void ViewerWalkingTowardAStillEnemy_SeesItOnceInRange()
    {
        var state = new EncounterState(20, 3, [Hero("hero", 0, 1, vision: 3), Goblin("gob", 9, 1)]);
        var (s, _) = Play(state, new() { ["hero"] = [PlannedAction.Move(6, 1)] });

        // The viewer moves too: looked up at the same moment. At step 6 it stands on (6, 1), 3 from the goblin.
        Assert.Equal([false, false, false, false, false, false, true], SeenAtSteps(s, "hero", "gob"));
        Assert.True(s.Seen(["hero"], "gob", Moment.Attack(0)));
    }

    [Fact]
    public void StillCombatants_KeepTheirCellAtEveryMoment_AndLaterTicksStartWhereTheLastEnded()
    {
        var state = new EncounterState(20, 3, [Hero("hero", 0, 1, vision: 4), Goblin("gob", 9, 1)]);
        var (s, _) = Play(state, new() { ["gob"] = [PlannedAction.Move(6, 1), PlannedAction.Move(4, 1)] });

        Assert.Equal(2, s.TickCount);
        Assert.Equal(new GridPosition(0, 1), s.PositionAt("hero", Moment.AtStep(0, 2)));
        Assert.Equal(new GridPosition(6, 1), s.PositionAt("gob", Moment.TickStart(1)));
        Assert.False(s.Seen(["hero"], "gob", Moment.Attack(0)));
        Assert.Equal([false, false, true], SeenAtSteps(s, "hero", "gob", tick: 1));
        Assert.Equal([Moment.AtStep(1, 0), Moment.AtStep(1, 1), Moment.AtStep(1, 2), Moment.Attack(1)], s.MomentsOf(1));
    }

    [Fact]
    public void WallsBlock_LikeTheVisionRule()
    {
        var map = BattleMap.Parse([
            "..........",
            "....#.....",
            "..........",
        ]);
        var state = new EncounterState(map, [Hero("hero", 2, 1, vision: 8), Goblin("gob", 7, 1)]);
        var (s, _) = Play(state, new() { ["gob"] = [PlannedAction.Move(5, 2)] });

        Assert.False(s.Seen(["hero"], "gob", Moment.TickStart(0)));
        Assert.True(s.Seen(["hero"], "gob", Moment.Attack(0)));
    }

    [Fact]
    public void ASourceThatFalls_SeesOnlyAdjacentCellsFromTheNextTick()
    {
        var state = new EncounterState(20, 3, [Hero("hero", 0, 1, vision: 8, hp: 1), Goblin("gob", 5, 1, ranged: 5)]);
        // The goblin shoots the hero down in tick 1 (d20 15 + 5 ≥ 10, damage 3), then idles in tick 2.
        var (s, outcome) = Play(state, new() { ["gob"] = [PlannedAction.Ranged("hero"), PlannedAction.Defend()] }, 15, 3);

        Assert.Equal(CombatantStatus.Downed, outcome.Next.Combatants.Single(c => c.Id == "hero").Status);
        Assert.True(s.Seen(["hero"], "gob", Moment.Attack(0))); // still standing when the shot lands
        Assert.Equal(CombatantStatus.Downed, s.StatusAt("hero", Moment.TickStart(1)));
        Assert.False(s.Seen(["hero"], "gob", Moment.TickStart(1)));
        Assert.False(s.Seen(["hero"], "gob", Moment.EndOfRound));
    }

    [Fact]
    public void AMoverAReactionDrops_StopsWhereItFell_AndItsStatusChangesAtThatStep()
    {
        // The hero walks away from the adjacent goblin: its opportunity attack (d20 18, damage 4) drops it at step 1.
        var state = new EncounterState(20, 3, [Hero("hero", 5, 1, vision: 8, hp: 2), Goblin("gob", 6, 1)]);
        var (s, outcome) = Play(state, new() { ["hero"] = [PlannedAction.Move(1, 1)] }, 18, 4);

        var move = outcome.Ticks[0].Movements.Single();
        Assert.Equal(StopReason.Fell, move.StopReason);
        Assert.Equal(CombatantStatus.Standing, s.StatusAt("hero", Moment.TickStart(0)));
        Assert.Equal(CombatantStatus.Downed, s.StatusAt("hero", Moment.AtStep(0, 1)));
        Assert.Equal(move.FinalPosition, s.PositionAt("hero", Moment.Attack(0)));
        // Downed on (4, 1): it still sees adjacent cells, not the goblin two cells away.
        Assert.False(s.Seen(["hero"], "gob", Moment.Attack(0)));
    }

    [Fact]
    public void AMoverBackedOffAnAllysCell_StandsOnItsReportedPath()
    {
        // B2: the goblin's move ends on its ally's cell, so it backs up to the last free cell of its path.
        var state = new EncounterState(20, 3, [Hero("hero", 0, 1, vision: 4), Goblin("gob", 9, 1), Goblin("friend", 5, 1)]);
        var (s, outcome) = Play(state, new() { ["gob"] = [PlannedAction.Move(5, 1)] });

        var move = outcome.Ticks[0].Movements.Single();
        Assert.Equal(new GridPosition(6, 1), move.FinalPosition);
        Assert.Equal(new GridPosition(6, 1), s.PositionAt("gob", Moment.AtStep(0, s.StepsIn(0))));
        Assert.Equal(new GridPosition(6, 1), s.PositionAt("gob", Moment.EndOfRound));
    }

    [Fact]
    public void Seen_AnUnknownIdOrNoSources_IsNeverSeen()
    {
        var state = new EncounterState(20, 3, [Hero("hero", 0, 1, vision: 4), Goblin("gob", 2, 1)]);
        var (s, _) = Play(state, []);

        Assert.True(s.Seen(["hero"], "gob", Moment.EndOfRound));
        Assert.False(s.Seen([], "gob", Moment.EndOfRound));
        Assert.False(s.Seen(["hero"], "nobody", Moment.Attack(0)));
        Assert.True(s.Seen(["hero"], "hero", Moment.TickStart(0))); // a source sees itself
    }
}
