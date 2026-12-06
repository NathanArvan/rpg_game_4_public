using System.Net.Http.Json;
using RpgGame.Api.Contracts.Campaigns;
using RpgGame.Api.Contracts.Characters;
using RpgGame.Api.Contracts.Hub;
using static RpgGame.Api.Contracts.Hub.HubEvents;

namespace RpgGame.Api.IntegrationTests.Hub;

/// <summary>
/// Information sharing over the real hub (3C PR 3, SPRINT_3C S1–S7): a GM and two players. The one placed at (2, 2) (the
/// "blind" one) can't see the goblin; the one at (12, 2) (the "seer") can. Which player gets which spawn follows the
/// session's player list, so the test asks the GM's map. With "shared" both see it; with "callout" the seer has to Call Out,
/// after which the other's next planning phase lists it as intel they can shoot at.
/// </summary>
[Collection(ApiCollection.Name)]
public class IntelHubTests(ApiFactory api) : IAsyncLifetime
{
    private HubClient _gm = null!;
    private HubClient _mira = null!;
    private HubClient _kestrel = null!;

    public async Task InitializeAsync()
    {
        _gm = await HubClient.ConnectNewUserAsync(api);
        _mira = await HubClient.ConnectNewUserAsync(api);
        _kestrel = await HubClient.ConnectNewUserAsync(api);
    }

    public async Task DisposeAsync()
    {
        await _gm.DisposeAsync();
        await _mira.DisposeAsync();
        await _kestrel.DisposeAsync();
    }

    private async Task<string> JoinWithCharacterAsync(HubClient player, string joinCode, string name)
    {
        using var http = player.Http(api);
        var character = await (await http.PostAsJsonAsync("/api/characters",
                new CreateCharacterRequest(name, "Human", "Fighter", 1, new BaseStatsDto(10, 10, 10, 10, 10, 10), 10, 10, "skirmisher")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CharacterResponse>();
        await player.InvokeAsync(Methods.JoinSession, joinCode, $"{name}'s player", character!.Id.ToString());
        return character.Id.ToString();
    }

    private sealed record Setup(string JoinCode, Dictionary<string, string> Ids, HubClient Seer, string SeerName, HubClient Blind);

    /// <summary>A fogged encounter on it-callout with a manual (GM-planned) goblin.</summary>
    private async Task<Setup> StartAsync(string intelSharing)
    {
        using var gmHttp = _gm.Http(api);
        var campaign = await (await gmHttp.PostAsJsonAsync("/api/campaigns", new CreateCampaignRequest("Intel IT")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CreateCampaignResponse>();
        var session = await (await gmHttp.PostAsync($"/api/campaigns/{campaign!.Id}/sessions", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<StartSessionResponse>();

        await _gm.InvokeAsync(Methods.JoinSession, session!.JoinCode, "GM", null);
        await JoinWithCharacterAsync(_mira, session.JoinCode, "Mira");
        await JoinWithCharacterAsync(_kestrel, session.JoinCode, "Kestrel");
        await _gm.InvokeAsync(Methods.AddMonster, session.JoinCode, "Goblin", false, "grunt", false);
        await _gm.InvokeAsync(Methods.StartEncounter, session.JoinCode, "it-callout", true, intelSharing);

        var started = await _gm.NextAsync<EncounterStartedPayload>(Events.EncounterStarted);
        var ids = started.Combatants.ToDictionary(c => c.CharacterName, c => c.Id);
        bool miraSees = started.Map.Positions[ids["Mira"]] == new PositionDto(12, 2);
        return new Setup(session.JoinCode, ids, miraSees ? _mira : _kestrel, miraSees ? "Mira" : "Kestrel", miraSees ? _kestrel : _mira);
    }

    private static PlannedActionArray Plan(params PlannedActionEntry[] entries) => new(entries.ToList());

    [Fact]
    public async Task Shared_both_players_see_what_either_sees_and_call_out_is_refused()
    {
        var (joinCode, ids, seer, _, blind) = await StartAsync("shared");

        var blindPlanning = await blind.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        var seerPlanning = await seer.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        Assert.Contains(blindPlanning.Combatants, c => c.Id == ids["Goblin"]);
        Assert.Contains(seerPlanning.Combatants, c => c.Id == ids["Goblin"]);
        Assert.Equal("shared", (await blind.NextAsync<EncounterStartedPayload>(Events.EncounterStarted)).IntelSharing);
        Assert.False(blindPlanning.ApCosts.ContainsKey("call_out"));
        Assert.Empty(blindPlanning.Intel!);

        await blind.InvokeAsync(Methods.PlanAction, joinCode, Plan(new PlannedActionEntry("call_out", null, null)), null);
        Assert.Equal("Call Out isn't used in this encounter.", (await blind.NextAsync<ActionRejectedPayload>(Events.ActionRejected)).Reason);
    }

    [Fact]
    public async Task Callout_a_report_puts_the_enemy_on_the_allys_map_as_targetable_intel()
    {
        var (joinCode, ids, seer, seerName, blind) = await StartAsync("callout");

        var blindPlanning = await blind.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        var seerPlanning = await seer.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        await _gm.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        Assert.DoesNotContain(blindPlanning.Combatants, c => c.Id == ids["Goblin"]);
        Assert.Contains(seerPlanning.Combatants, c => c.Id == ids["Goblin"]);
        Assert.Equal(1, blindPlanning.ApCosts["call_out"]);

        // The blind player can't shoot what they don't know about.
        await blind.InvokeAsync(Methods.PlanAction, joinCode, Plan(new PlannedActionEntry("ranged_attack", null, ids["Goblin"])), null);
        Assert.Equal("Unknown target.", (await blind.NextAsync<ActionRejectedPayload>(Events.ActionRejected)).Reason);

        // The seer calls out; the other player and the goblin defend.
        await seer.InvokeAsync(Methods.PlanAction, joinCode, Plan(new PlannedActionEntry("call_out", null, null)), null);
        await blind.InvokeAsync(Methods.PlanAction, joinCode, Plan(new PlannedActionEntry("defend", null, null)), null);
        await _gm.InvokeAsync(Methods.LockInEnemies, joinCode);
        await seer.InvokeAsync(Methods.LockIn, joinCode);
        await blind.InvokeAsync(Methods.LockIn, joinCode);

        var gmRound = await _gm.NextAsync<ResolutionPayload>(Events.ResolutionCompleted);
        var blindRound = await blind.NextAsync<ResolutionPayload>(Events.ResolutionCompleted);
        var call = Assert.Single(blindRound.Ticks[0].CallOuts!);
        Assert.Equal($"{seerName} calls out: Goblin at (12, 8)", call.FeedText);
        Assert.Equal(call.FeedText, gmRound.Ticks[0].CallOuts!.Single().FeedText);

        // Round 2: the goblin is still out of the blind player's sight, but on their map as the seer's report, and they can
        // shoot at it.
        var blindRound2 = await blind.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        Assert.DoesNotContain(blindRound2.Combatants, c => c.Id == ids["Goblin"]);
        var intel = Assert.Single(blindRound2.Intel!);
        Assert.Equal(new IntelDto(ids["Goblin"], "Goblin", new PositionDto(12, 8), 1, 0, "reported", seerName, Targetable: true), intel);
        // The seer still sees it: no ghost for them. The GM gets no intel.
        Assert.Empty((await seer.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted)).Intel!);
        Assert.Null((await _gm.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted)).Intel);

        await blind.InvokeAsync(Methods.PlanAction, joinCode, Plan(new PlannedActionEntry("ranged_attack", null, ids["Goblin"])), null);
        await Task.Delay(200);
        Assert.Single(blind.All<ActionRejectedPayload>(Events.ActionRejected));

        ContractShape.AssertEventsMatch(_gm.Events);
        ContractShape.AssertEventsMatch(_mira.Events);
        ContractShape.AssertEventsMatch(_kestrel.Events);
    }
}
