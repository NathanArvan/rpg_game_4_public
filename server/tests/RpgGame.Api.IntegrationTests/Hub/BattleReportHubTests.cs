using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RpgGame.Api.Contracts.Battles;
using RpgGame.Api.Contracts.Campaigns;
using RpgGame.Api.Contracts.Characters;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Infrastructure.Data;
using static RpgGame.Api.Contracts.Hub.HubEvents;

namespace RpgGame.Api.IntegrationTests.Hub;

/// <summary>Battle reports (H2.2b, SPRINT_H2_2B) end to end: battles fought over the hub, their reports read over REST.</summary>
[Collection(ApiCollection.Name)]
public class BattleReportHubTests(ApiFactory api) : IAsyncLifetime
{
    private HubClient _gm = null!;
    private HubClient _player = null!;
    private HubClient _stranger = null!;

    public async Task InitializeAsync()
    {
        _gm = await HubClient.ConnectNewUserAsync(api);
        _player = await HubClient.ConnectNewUserAsync(api);
        _stranger = await HubClient.ConnectNewUserAsync(api);
    }

    public async Task DisposeAsync()
    {
        await _gm.DisposeAsync();
        await _player.DisposeAsync();
        await _stranger.DisposeAsync();
    }

    private static PlannedActionArray Melee(string targetId) => new([new PlannedActionEntry("melee_attack", null, targetId)]);

    private async Task<BattleReportDto> ReportAsync(HubClient user, string encounterId)
    {
        using var http = user.Http(api);
        return (await http.GetFromJsonAsync<BattleReportDto>($"/api/battles/{encounterId}"))!;
    }

    private async Task<HttpStatusCode> StatusAsync(HubClient user, string encounterId)
    {
        using var http = user.Http(api);
        return (await http.GetAsync($"/api/battles/{encounterId}")).StatusCode;
    }

    private async Task<BattleListDto> ListAsync(HubClient user, string query = "")
    {
        using var http = user.Http(api);
        return (await http.GetFromJsonAsync<BattleListDto>($"/api/battles{query}"))!;
    }

    /// <summary>it-duel to victory: round 1 hits for 4 and misses nothing, round 2 for 6 (Goblin: 10 HP, Dodge 10).</summary>
    private async Task<string> WinDuelAsync(HubClient user)
    {
        var battle = await user.InvokeAsync<QuickBattleStartedResult>(Methods.StartQuickBattle, "it-duel", false);
        var started = await user.NextAsync<EncounterStartedPayload>(Events.EncounterStarted);
        var ids = started.Combatants.ToDictionary(c => c.CharacterName, c => c.Id);
        for (int round = 1; round <= 2; round++)
        {
            await user.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
            if (round == 2) Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(user, started.EncounterId)); // not while it's fought
            api.Dice.Script(15, round == 1 ? 4 : 6);
            await user.InvokeAsync(Methods.PlanAction, battle.JoinCode, Melee(ids["Goblin"]), ids["Hero"]);
            await user.InvokeAsync(Methods.LockIn, battle.JoinCode);
            await user.InvokeAsync(Methods.LockInEnemies, battle.JoinCode);
        }
        await user.NextAsync<EncounterEndedPayload>(Events.EncounterEnded);
        return started.EncounterId;
    }

    [Fact]
    public async Task A_finished_battle_has_a_report_as_soon_as_its_end_is_announced()
    {
        var id = await WinDuelAsync(_player);

        var report = await ReportAsync(_player, id);
        Assert.Equal(("it-duel", "party", 2, false), (report.PresetId, report.WinningSide, report.Rounds, report.FogOfWar));
        var hero = report.Combatants.Single(c => c.Name == "Hero");
        var goblin = report.Combatants.Single(c => c.Name == "Goblin");
        Assert.True(hero.IsMine);
        Assert.False(goblin.IsMine); // Quick Battle's user owns the row, but it isn't theirs to play
        Assert.Equal((2, 2, 10, 15.0, 1), (hero.Stats.AttacksRolled, hero.Stats.Hits, hero.Stats.DamageDealt, hero.Stats.D20Average, hero.Stats.FallsCaused));
        Assert.Equal((10, 0, "dead", 10), (goblin.StartHp, goblin.EndHp, goblin.Status, goblin.Stats.DamageTaken));
        Assert.Equal("Melee attack", Assert.Single(hero.Stats.Actions).Name);
        Assert.Equal($"Left {hero.Stats.ApAvailable - 4} of {hero.Stats.ApAvailable} AP unspent.", Assert.Single(hero.Insights).Text); // two 2-AP attacks
        Assert.Empty(goblin.Insights);
        Assert.Equal([4, 6], report.RoundDetails.Select(r => r.Combatants.Single(c => c.Id == hero.Id).DamageDealt));

        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(_stranger, id));
        using var anonymous = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/battles/{id}")).StatusCode);
    }

    [Fact]
    public async Task Past_battles_are_listed_newest_first_and_filtered_and_the_same_setup_has_the_same_hash()
    {
        var first = await WinDuelAsync(_player);
        var second = await WinDuelAsync(_player);

        var list = await ListAsync(_player);
        Assert.Equal((2, 1), (list.Total, list.Page));
        Assert.Equal([second, first], list.Battles.Select(b => b.EncounterId.ToString()));
        Assert.Equal(["Hero"], list.Battles[0].MyCharacters);
        Assert.Equal("Quick Battle — IT: Duel", list.Battles[0].Name);
        Assert.Equal(2, (await ListAsync(_player, "?presetId=it-duel&outcome=party")).Total);
        Assert.Equal(0, (await ListAsync(_player, "?outcome=enemy")).Total);
        Assert.Empty((await ListAsync(_player, "?page=2")).Battles);
        Assert.Equal(0, (await ListAsync(_stranger)).Total);

        var hashes = await api.InScopeAsync(async sp => await sp.GetRequiredService<AppDbContext>().Encounters
            .Where(e => e.Id == Guid.Parse(first) || e.Id == Guid.Parse(second)).Select(e => e.SetupHash).ToListAsync());
        Assert.NotNull(hashes[0]);
        Assert.Equal(hashes[0], hashes[1]);
    }

    [Fact]
    public async Task An_abandoned_battle_says_its_round_and_shows_the_GM_what_the_player_never_saw()
    {
        // As FogHubTests: on it-fog Mira sees the near goblin; the far one stays out of sight.
        using var gmHttp = _gm.Http(api);
        var campaign = await (await gmHttp.PostAsJsonAsync("/api/campaigns", new CreateCampaignRequest("Report IT")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CreateCampaignResponse>();
        var session = await (await gmHttp.PostAsync($"/api/campaigns/{campaign!.Id}/sessions", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<StartSessionResponse>();
        using var playerHttp = _player.Http(api);
        var mira = await (await playerHttp.PostAsJsonAsync("/api/characters", new CreateCharacterRequest("Mira", "mystic")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CharacterDto>();
        await _gm.InvokeAsync(Methods.JoinSession, session!.JoinCode, "GM", null);
        await _player.InvokeAsync(Methods.JoinSession, session.JoinCode, "Mira's player", mira!.Id.ToString());
        await _gm.InvokeAsync(Methods.AddMonster, session.JoinCode, "Near Goblin", false, "grunt", false);
        await _gm.InvokeAsync(Methods.AddMonster, session.JoinCode, "Far Goblin", false, "grunt", false);
        await _gm.InvokeAsync(Methods.StartEncounter, session.JoinCode, "it-fog", true, null);
        var started = await _gm.NextAsync<EncounterStartedPayload>(Events.EncounterStarted);

        // Nobody plans: everyone defends. Then the GM ends it during round 2's planning.
        await _gm.InvokeAsync(Methods.ForceResolve, session.JoinCode);
        await _gm.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted, p => p.RoundNumber == 2);
        await _gm.InvokeAsync(Methods.AbandonEncounter, session.JoinCode);
        var ended = await _player.NextAsync<EncounterEndedPayload>(Events.EncounterEnded);
        Assert.Equal(("abandoned", 2), (ended.WinningSide, ended.FinalRoundNumber));

        var full = await ReportAsync(_gm, started.EncounterId);
        Assert.Equal(("abandoned", 1), (full.WinningSide, full.Rounds)); // one round was resolved
        Assert.Equal(["Far Goblin", "Mira", "Near Goblin"], full.Combatants.Select(c => c.Name).Order());

        var seen = await ReportAsync(_player, started.EncounterId);
        Assert.Equal(["Mira", "Near Goblin", "Unseen enemies"], seen.Combatants.Select(c => c.Name).Order());
        Assert.Equal((null, null), (seen.Combatants.Single(c => c.Unseen).MaxHp, seen.Combatants.Single(c => c.Unseen).ProfileName));
    }
}
