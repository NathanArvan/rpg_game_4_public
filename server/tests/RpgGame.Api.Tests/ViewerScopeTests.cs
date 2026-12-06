using RpgGame.Api.Models;
using RpgGame.Api.Services;

namespace RpgGame.Api.Tests;

/// <summary>Who watches an encounter and through whose eyes (3C PR 1, SPRINT_3C V1, V11).</summary>
public class ViewerScopeTests
{
    private static ActiveEncounterEntry Encounter(string? gm, params CombatantRef[] combatants) =>
        new("enc", "planning", 1, DateTimeOffset.UnixEpoch, combatants.ToList(), FogOfWar: true, GmUserId: gm);

    private static ActiveEncounterEntry CallOutEncounter(string? gm, params CombatantRef[] combatants) =>
        Encounter(gm, combatants) with { IntelSharing = "callout" };

    [Fact]
    public void CallOutEncounter_GmSeesEverything_PlayersSeeThroughTheirOwnCharacters()
    {
        var encounter = CallOutEncounter("gm",
            new CombatantRef("p1", "alice"), new CombatantRef("p2", "bob"),
            new CombatantRef("m1", "gm", "monster", true));

        var viewers = ViewerScope.ViewersOf(encounter, ["gm", "alice", "bob"]);

        Assert.Equal(3, viewers.Count);
        Assert.Equal(new Viewer("gm", true, []).IsGm, viewers.Single(v => v.UserId == "gm").IsGm);
        Assert.Empty(viewers.Single(v => v.UserId == "gm").SourceIds);
        Assert.Equal(["p1"], viewers.Single(v => v.UserId == "alice").SourceIds);
        Assert.Equal(["p2"], viewers.Single(v => v.UserId == "bob").SourceIds);
        Assert.False(viewers.Single(v => v.UserId == "bob").IsGm);
        Assert.Equal("user:alice", viewers.Single(v => v.UserId == "alice").IntelKey);
        Assert.True(encounter.CallOutAllowed);
    }

    [Fact]
    public void SharedEncounter_EveryPlayerSeesThroughTheWholeParty_AndSharesOneIntelList()
    {
        // 3C.2, SPRINT_3C S1: "shared" (the default) gives every party player the party's sight.
        var encounter = Encounter("gm",
            new CombatantRef("p1", "alice"), new CombatantRef("p2", "bob"),
            new CombatantRef("m1", "gm", "monster", true));

        var viewers = ViewerScope.ViewersOf(encounter, ["gm", "alice", "bob"]);

        Assert.Equal(["p1", "p2"], viewers.Single(v => v.UserId == "alice").SourceIds);
        Assert.Equal(["p1", "p2"], viewers.Single(v => v.UserId == "bob").SourceIds);
        Assert.Equal("party", viewers.Single(v => v.UserId == "bob").IntelKey);
        Assert.False(encounter.CallOutAllowed);
        Assert.Equal([("party", (IReadOnlyList<string>)["p1", "p2"])],
            ViewerScope.IntelKeys(encounter).Select(k => (k.Key, k.SourceIds)).ToList(), new IntelKeyComparer());
    }

    [Fact]
    public void CallOutEncounter_KeepsOneIntelListPerPlayer()
    {
        var encounter = CallOutEncounter("gm",
            new CombatantRef("p1", "alice"), new CombatantRef("p2", "bob"), new CombatantRef("p3", "alice"),
            new CombatantRef("m1", "gm", "monster", true));

        var keys = ViewerScope.IntelKeys(encounter);

        Assert.Equal(["user:alice", "user:bob"], keys.Select(k => k.Key));
        Assert.Equal(["p1", "p3"], keys[0].SourceIds);
    }

    private sealed class IntelKeyComparer : IEqualityComparer<(string, IReadOnlyList<string>)>
    {
        public bool Equals((string, IReadOnlyList<string>) x, (string, IReadOnlyList<string>) y) =>
            x.Item1 == y.Item1 && x.Item2.SequenceEqual(y.Item2);
        public int GetHashCode((string, IReadOnlyList<string>) obj) => obj.Item1.GetHashCode();
    }

    [Fact]
    public void QuickBattle_ItsUserIsAPartyViewer_SeeingThroughEveryPartyCharacter()
    {
        // Quick Battle: one user owns every row (party and monsters) and has no GM viewer.
        var encounter = Encounter(null,
            new CombatantRef("p1", "u"), new CombatantRef("p2", "u"),
            new CombatantRef("m1", "u", "monster", true));

        var viewer = Assert.Single(ViewerScope.ViewersOf(encounter, []));

        Assert.Equal("u", viewer.UserId);
        Assert.False(viewer.IsGm);
        Assert.Equal(["p1", "p2"], viewer.SourceIds);
    }

    [Fact]
    public void ConnectedUserWithoutACharacter_IsAViewerWithNoSight_AndAnAbsentGmIsStillAViewer()
    {
        var encounter = Encounter("gm", new CombatantRef("p1", "alice"));

        var viewers = ViewerScope.ViewersOf(encounter, ["watcher"]);

        Assert.Equal(["watcher", "alice", "gm"], viewers.Select(v => v.UserId));
        Assert.Empty(viewers[0].SourceIds);
        Assert.True(viewers[2].IsGm);
    }

    [Fact]
    public void Group_IsPerSessionAndUser() =>
        Assert.Equal("session:00000000-0000-0000-0000-000000000001:user:u1",
            ViewerScope.Group(Guid.Parse("00000000-0000-0000-0000-000000000001"), "u1"));
}
