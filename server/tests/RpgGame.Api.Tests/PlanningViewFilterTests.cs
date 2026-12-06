using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Services;
using RpgGame.Rules;

namespace RpgGame.Api.Tests;

/// <summary>What a viewer is sent at the start of a round with fog of war on (3C PR 1, SPRINT_3C V8, V9).</summary>
public class PlanningViewFilterTests
{
    // Hero (vision 4) at (0, 2); Scout (vision 8) at (9, 2); a wall at (3, 2).
    //   near goblin (2, 1): seen by the hero
    //   hidden goblin (5, 2): in the hero's range but behind the wall; 4 from the scout (seen by her)
    //   far goblin (19, 2): seen by nobody
    private static readonly EncounterState State = new(BattleMap.Parse([
        "....................",
        "....................",
        "...#................",
        "....................",
    ]), [
        Combatant("hero", "party", 0, 2, vision: 4),
        Combatant("scout", "party", 9, 2, vision: 8),
        Combatant("near", "enemy", 2, 1),
        Combatant("hidden", "enemy", 5, 2),
        Combatant("far", "enemy", 19, 2),
    ]);

    [Fact]
    public void Player_KnowsEveryAlly_AndTheEnemiesTheirOwnCharactersSee()
    {
        var known = PlanningViewFilter.KnownIds(State, new Viewer("alice", false, ["hero"]))!;
        Assert.Equal(["hero", "near", "scout"], known.Order());
    }

    [Fact]
    public void SeveralCharacters_SeeTheUnionOfTheirSight()
    {
        var known = PlanningViewFilter.KnownIds(State, new Viewer("u", false, ["hero", "scout"]))!;
        Assert.Equal(["hero", "hidden", "near", "scout"], known.Order());
    }

    [Fact]
    public void Gm_KnowsEverything() => Assert.Null(PlanningViewFilter.KnownIds(State, new Viewer("gm", true, [])));

    [Fact]
    public void EncounterStarted_DropsUnseenCombatantsAndTheirPositions()
    {
        var payload = new EncounterStartedPayload("enc",
            State.Combatants.Select(c => new CombatantDto(c.Id, "", "", c.Name, 10, 10)).ToList(),
            new MapDto(20, 4, State.Combatants.ToDictionary(c => c.Id, c => new PositionDto(c.Position!.Value.X, c.Position.Value.Y)),
                null, null, [], [], null, [], null),
            FogOfWar: true);
        var known = PlanningViewFilter.KnownIds(State, new Viewer("alice", false, ["hero"]));

        var filtered = PlanningViewFilter.ForViewer(payload, known);

        Assert.Equal(["hero", "scout", "near"], filtered.Combatants.Select(c => c.Id));
        Assert.Equal(["hero", "near", "scout"], filtered.Map.Positions.Keys.Order());
        Assert.True(filtered.FogOfWar);
        Assert.Same(payload, PlanningViewFilter.ForViewer(payload, null)); // the GM's copy is the payload itself
    }

    [Fact]
    public void PlanningPhaseStarted_DropsUnseenRows()
    {
        var payload = new PlanningPhaseStartedPayload(2, 0,
            State.Combatants.Select(c => new PlanningCombatantDto(c.Id, "", c.Name, 10, 10, false)).ToList(), []);
        var known = PlanningViewFilter.KnownIds(State, new Viewer("alice", false, ["hero"]));

        Assert.Equal(["hero", "scout", "near"], PlanningViewFilter.ForViewer(payload, known).Combatants.Select(c => c.Id));
    }

    [Fact]
    public void Positions_OnlyKnownCombatants()
    {
        var known = PlanningViewFilter.KnownIds(State, new Viewer("alice", false, ["hero"]));
        Assert.Equal(["hero", "near", "scout"], PlanningViewFilter.Positions(State, known).Keys.Order());
        Assert.Equal(5, PlanningViewFilter.Positions(State, null).Count);
    }

    [Fact]
    public void DownedCharacter_SeesOnlyAdjacentCells()
    {
        var state = State with
        {
            Combatants = State.Combatants.Select(c => c.Id == "hero" ? c with { Status = CombatantStatus.Downed, Hp = 0 } : c).ToList(),
        };
        var known = PlanningViewFilter.KnownIds(state, new Viewer("alice", false, ["hero"]))!;
        Assert.DoesNotContain("near", known); // (2, 1) is two away
    }

    private static CombatantState Combatant(string id, string team, int x, int y, int vision = 8) =>
        new(id, id, 10, CombatProfile.Default with { VisionRange = vision }, new GridPosition(x, y)) { Team = team };
}
