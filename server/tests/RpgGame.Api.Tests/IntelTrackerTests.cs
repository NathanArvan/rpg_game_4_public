using RpgGame.Api.Models;
using RpgGame.Api.Services;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

/// <summary>Last known enemy positions (3C.2, SPRINT_3C S4): how one viewer key's list changes after a round.</summary>
public class IntelTrackerTests
{
    private static CombatantState Party(string id, int x, int y, int vision = 4) =>
        new(id, id, 20, CombatProfile.Default with { VisionRange = vision, CanBeDowned = true }, new GridPosition(x, y)) { Team = "party" };

    private static CombatantState Enemy(string id, int x, int y, int hp = 10) =>
        new(id, id, hp, CombatProfile.Default, new GridPosition(x, y)) { Team = "enemy" };

    private static List<IntelEntry> Update(
        EncounterState start, Dictionary<string, IReadOnlyList<PlannedAction>> plans, string[] sources, int round,
        IReadOnlyList<IntelEntry>? existing = null, params int[] dice)
    {
        var outcome = RoundResolver.Resolve(start, plans, new ScriptedDice(dice));
        return IntelTracker.Update(existing ?? [], sources, start, outcome, RoundSightings.Build(start, outcome), round);
    }

    [Fact]
    public void AnEnemyWalkingOutOfSight_LeavesAGhostWhereItWasLastSeen()
    {
        var start = new EncounterState(20, 3, [Party("hero", 0, 1), Enemy("gob", 3, 1)]);
        var intel = Update(start, new() { ["gob"] = [PlannedAction.Move(9, 1)] }, ["hero"], round: 2);

        // x = 3, 4 seen (vision 4); 5 onward not.
        Assert.Equal([new IntelEntry("gob", "gob", new Position(4, 1), 2, 0, "seen")], intel);
    }

    [Fact]
    public void AnEnemySeenAtTheEndOfTheRound_HasNoGhost_AndClearsAnOldOne()
    {
        var start = new EncounterState(20, 3, [Party("hero", 0, 1), Enemy("gob", 3, 1)]);
        var old = new IntelEntry("gob", "gob", new Position(15, 1), 1, 0, "seen");
        Assert.Empty(Update(start, new(), ["hero"], round: 2, [old]));
    }

    [Fact]
    public void AnEnemySeenEscaping_LeavesNoGhost_AnUnseenOneKeepsIt()
    {
        // SPRINT_H2_2 E8
        var old = new IntelEntry("gob", "gob", new Position(19, 1), 1, 0, "seen");
        var plans = new Dictionary<string, IReadOnlyList<PlannedAction>> { ["gob"] = [PlannedAction.Escape()] };
        Assert.Empty(Update(new EncounterState(20, 3, [Party("hero", 16, 1), Enemy("gob", 19, 1)]), plans, ["hero"], round: 2, [old]));
        Assert.Equal([old], Update(new EncounterState(20, 3, [Party("hero", 0, 1), Enemy("gob", 19, 1)]), plans, ["hero"], round: 2, [old]));
    }

    [Fact]
    public void AnAllysCallOut_IsReportedIntel_ForAKeyThatDoesntSeeForTheCaller()
    {
        var start = new EncounterState(20, 3, [Party("hero", 0, 1, vision: 2), Party("scout", 10, 1), Enemy("gob", 13, 1)]);
        var plans = new Dictionary<string, IReadOnlyList<PlannedAction>> { ["scout"] = [PlannedAction.Defend(), PlannedAction.CallOut()] };

        Assert.Equal([new IntelEntry("gob", "gob", new Position(13, 1), 3, 1, "reported", "scout")], Update(start, plans, ["hero"], round: 3));
        // The Scout's own key saw it, and still does: nothing to remember.
        Assert.Empty(Update(start, plans, ["scout"], round: 3));
    }

    [Fact]
    public void ASightingAfterAReport_WinsOverIt()
    {
        // The Scout reports the Goblin in tick 1; in tick 2 the Goblin walks past the Hero (vision 1) and on out of its sight.
        var start = new EncounterState(30, 3, [Party("hero", 5, 0, vision: 1), Party("scout", 12, 1, vision: 6), Enemy("gob", 8, 1)]);
        var intel = Update(start, new()
        {
            ["scout"] = [PlannedAction.CallOut()],
            ["gob"] = [PlannedAction.Defend(), PlannedAction.Disengage(2, 1)], // no opportunity attack from the Hero
        }, ["hero"], round: 1);

        Assert.Equal([new IntelEntry("gob", "gob", new Position(4, 1), 1, 1, "seen")], intel);
    }

    [Fact]
    public void AnOldGhost_GoesWhenItsCellIsSeenEmpty_OrWhenItExpires_ElseItStays()
    {
        var start = new EncounterState(20, 3, [Party("hero", 0, 1), Enemy("gob", 15, 1)]);
        var inSight = new IntelEntry("gob", "gob", new Position(3, 1), 1, 0, "seen");
        var outOfSight = inSight with { Cell = new Position(10, 1) };

        Assert.Empty(Update(start, new(), ["hero"], round: 2, [inSight]));
        Assert.Equal([outOfSight], Update(start, new(), ["hero"], round: 3, [outOfSight]));
        Assert.Empty(Update(start, new(), ["hero"], round: 4, [outOfSight]));
    }

    [Fact]
    public void AnEnemySeenDying_LeavesNoGhost_ButOneThatDiesOutOfSightKeepsIt()
    {
        // The archer kills the Goblin in view and the Hero walks away: nothing to remember.
        var start = new EncounterState(20, 3, [Party("hero", 2, 1), Enemy("gob", 4, 1, hp: 1)]);
        Assert.Empty(Update(start, new()
        {
            ["hero"] = [PlannedAction.Ranged("gob"), PlannedAction.Move(0, 0), PlannedAction.Move(0, 2)],
        }, ["hero"], round: 1, null, 20, 1));

        var far = new EncounterState(20, 3, [Party("hero", 0, 1), Party("archer", 15, 0), Enemy("gob", 12, 1, hp: 1)]);
        var old = new IntelEntry("gob", "gob", new Position(12, 1), 1, 0, "seen");
        Assert.Equal([old], Update(far, new() { ["archer"] = [PlannedAction.Ranged("gob")] }, ["hero"], round: 2, [old], 20, 1));
    }

    [Theory]
    [InlineData(4, 3, true)]
    [InlineData(4, 2, false)]
    [InlineData(4, 4, false)]
    public void OnlyIntelFromTheRoundJustPlayed_IsTargetable(int planningRound, int gathered, bool targetable) =>
        Assert.Equal(targetable, IntelTracker.Targetable(new IntelEntry("g", "g", new Position(0, 0), gathered, 0, "seen"), planningRound));
}
