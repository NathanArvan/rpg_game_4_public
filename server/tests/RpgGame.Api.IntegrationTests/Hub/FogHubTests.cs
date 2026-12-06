using System.Net.Http.Json;
using RpgGame.Api.Contracts.Campaigns;
using RpgGame.Api.Contracts.Characters;
using RpgGame.Api.Contracts.Hub;
using static RpgGame.Api.Contracts.Hub.HubEvents;

namespace RpgGame.Api.IntegrationTests.Hub;

/// <summary>
/// Fog of war over the real hub (3C PR 1, SPRINT_3C V8, V9, V11): a GM and a player in one session, each on their own
/// connection. The GM is sent everything; the player only allies and the enemies their character sees.
/// </summary>
[Collection(ApiCollection.Name)]
public class FogHubTests(ApiFactory api) : IAsyncLifetime
{
    private HubClient _gm = null!;
    private HubClient _player = null!;

    public async Task InitializeAsync()
    {
        _gm = await HubClient.ConnectNewUserAsync(api);
        _player = await HubClient.ConnectNewUserAsync(api);
    }

    public async Task DisposeAsync()
    {
        await _gm.DisposeAsync();
        await _player.DisposeAsync();
    }

    /// <summary>GM campaign + session, a player with a skirmisher (vision 8), two AI goblins, then a fogged encounter on it-fog.</summary>
    /// <param name="nearHidden">Stage the near goblin Hidden (3C PR 4).</param>
    private async Task<(string JoinCode, Dictionary<string, string> Ids)> StartFoggedEncounterAsync(
        bool fog = true, bool ai = true, bool nearHidden = false)
    {
        using var gmHttp = _gm.Http(api);
        var campaign = await (await gmHttp.PostAsJsonAsync("/api/campaigns", new CreateCampaignRequest("Fog IT")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CreateCampaignResponse>();
        var session = await (await gmHttp.PostAsync($"/api/campaigns/{campaign!.Id}/sessions", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<StartSessionResponse>();

        using var playerHttp = _player.Http(api);
        var character = await (await playerHttp.PostAsJsonAsync("/api/characters",
                new CreateCharacterRequest("Mira", "Human", "Fighter", 1, new BaseStatsDto(10, 10, 10, 10, 10, 10), 10, 10, "skirmisher")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CharacterResponse>();

        await _gm.InvokeAsync(Methods.JoinSession, session!.JoinCode, "GM", null);
        await _player.InvokeAsync(Methods.JoinSession, session.JoinCode, "Mira's player", character!.Id.ToString());
        await _gm.InvokeAsync(Methods.AddMonster, session.JoinCode, "Near Goblin", ai, "grunt", nearHidden);
        await _gm.InvokeAsync(Methods.AddMonster, session.JoinCode, "Far Goblin", ai, "grunt", false);
        await _gm.InvokeAsync(Methods.StartEncounter, session.JoinCode, "it-fog", fog, null);

        var gmStarted = await _gm.NextAsync<EncounterStartedPayload>(Events.EncounterStarted);
        return (session.JoinCode, gmStarted.Combatants.ToDictionary(c => c.CharacterName, c => c.Id));
    }

    [Fact]
    public async Task The_player_is_sent_only_what_their_character_sees_and_the_GM_everything()
    {
        var (_, ids) = await StartFoggedEncounterAsync();

        var gmStarted = _gm.All<EncounterStartedPayload>(Events.EncounterStarted).Single();
        var playerStarted = await _player.NextAsync<EncounterStartedPayload>(Events.EncounterStarted);
        Assert.True(gmStarted.FogOfWar);
        Assert.True(playerStarted.FogOfWar);
        Assert.Equal(["Far Goblin", "Mira", "Near Goblin"], gmStarted.Combatants.Select(c => c.CharacterName).Order());
        Assert.Equal(["Mira", "Near Goblin"], playerStarted.Combatants.Select(c => c.CharacterName).Order());
        Assert.Equal(new[] { ids["Mira"], ids["Near Goblin"] }.Order(), playerStarted.Map.Positions.Keys.Order());
        Assert.Equal(3, gmStarted.Map.Positions.Count);
        Assert.Equal(8, playerStarted.Combatants.Single(c => c.CharacterName == "Mira").VisionRange);

        var gmPlanning = await _gm.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        var playerPlanning = await _player.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        Assert.Equal(3, gmPlanning.Combatants.Count);
        Assert.Equal(["Mira", "Near Goblin"], playerPlanning.Combatants.Select(c => c.CharacterName).Order());

        // The AI goblins lock in as the phase opens: only the GM hears about it.
        Assert.Equal(["Far Goblin", "Near Goblin"],
            (await WaitForLockInsAsync(_gm, 2)).Order());
        await Task.Delay(200);
        Assert.Empty(_player.All<PlayerLockedInPayload>(Events.PlayerLockedIn));

        // Nothing the player received once the encounter started names the far goblin, anywhere in the raw JSON. (Monsters
        // staged in the lobby are still announced there: fog is chosen when the encounter starts.)
        var sinceStart = _player.Events.SkipWhile(e => e.Name != Events.EncounterStarted).ToList();
        Assert.NotEmpty(sinceStart);
        Assert.DoesNotContain(sinceStart, e => e.Payload.GetRawText().Contains(ids["Far Goblin"]) || e.Payload.GetRawText().Contains("Far Goblin"));

        ContractShape.AssertEventsMatch(_gm.Events);
        ContractShape.AssertEventsMatch(_player.Events);
    }

    [Fact]
    public async Task Planning_at_an_unseen_monster_is_rejected_as_an_unknown_target()
    {
        var (joinCode, ids) = await StartFoggedEncounterAsync();
        await _player.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);

        await _player.InvokeAsync(Methods.PlanAction, joinCode,
            new PlannedActionArray([new PlannedActionEntry("ranged_attack", null, ids["Far Goblin"])]), null);
        var rejected = await _player.NextAsync<ActionRejectedPayload>(Events.ActionRejected);
        Assert.Equal("Unknown target.", rejected.Reason);

        // The one Mira sees is fine.
        await _player.InvokeAsync(Methods.PlanAction, joinCode,
            new PlannedActionArray([new PlannedActionEntry("ranged_attack", null, ids["Near Goblin"])]), null);
        await Task.Delay(200);
        Assert.Single(_player.All<ActionRejectedPayload>(Events.ActionRejected));
    }

    [Fact]
    public async Task Without_fog_everyone_gets_everything_as_before()
    {
        var (_, _) = await StartFoggedEncounterAsync(fog: false);

        var playerStarted = await _player.NextAsync<EncounterStartedPayload>(Events.EncounterStarted);
        Assert.False(playerStarted.FogOfWar);
        Assert.Equal(3, playerStarted.Combatants.Count);
        Assert.Equal(2, (await WaitForLockInsAsync(_player, 2)).Count);
    }

    [Fact]
    public async Task Playback_is_filtered_per_viewer()
    {
        // 3C PR 2 (SPRINT_3C V7): the GM walks the near goblin out of Mira's sight (vision 8) and has the far goblin, 17
        // cells away, shoot her (d20 15 ≥ dodge 12, 3 damage).
        var (joinCode, ids) = await StartFoggedEncounterAsync(ai: false);
        await _player.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        await _gm.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);

        api.Dice.Script(15, 3);
        await _gm.InvokeAsync(Methods.PlanEnemyAction, joinCode, ids["Near Goblin"],
            new PlannedActionArray([new PlannedActionEntry("move", new PositionDto(2, 11), null)]));
        await _gm.InvokeAsync(Methods.PlanEnemyAction, joinCode, ids["Far Goblin"],
            new PlannedActionArray([new PlannedActionEntry("ranged_attack", null, ids["Mira"])]));
        await _gm.InvokeAsync(Methods.LockInEnemies, joinCode);
        await _player.InvokeAsync(Methods.PlanAction, joinCode, new PlannedActionArray([new PlannedActionEntry("defend", null, null)]), null);
        await _player.InvokeAsync(Methods.LockIn, joinCode);

        var gm = await _gm.NextAsync<ResolutionPayload>(Events.ResolutionCompleted);
        var player = await _player.NextAsync<ResolutionPayload>(Events.ResolutionCompleted);
        Assert.Equal(0, api.Dice.Remaining);

        // The GM sees the whole walk and who shot.
        Assert.False(gm.Fogged);
        var gmMove = gm.Ticks[0].Movements.Single(m => m.CombatantId == ids["Near Goblin"]);
        Assert.Equal(6, gmMove.Path.Count);
        Assert.Null(gmMove.PathSteps);
        var gmShot = gm.Ticks[0].Attacks.Single();
        Assert.Equal((ids["Far Goblin"], "Far Goblin shoots at Mira for 3 damage (HP: 16 → 13)"), (gmShot.AttackerId, gmShot.FeedText));

        // Mira's player sees the goblin until it walks out of sight, and an anonymous shot.
        Assert.True(player.Fogged);
        var move = player.Ticks[0].Movements.Single(m => m.CombatantId == ids["Near Goblin"]);
        Assert.Equal([0, 1, 2, 3, 4], move.PathSteps);
        Assert.Equal(new PositionDto(2, 10), move.Path[^1]);
        Assert.Null(move.FinalPosition);
        var shot = player.Ticks[0].Attacks.Single();
        Assert.Null(shot.AttackerId);
        Assert.Equal((ids["Mira"], 13, "An unseen enemy hits Mira for 3 damage (HP: 16 → 13)"), (shot.TargetId, shot.TargetNewHp, shot.FeedText));
        Assert.Equal(["Mira"], player.UpdatedCombatants.Select(c => c.CharacterName));

        // Next round: the near goblin is out of sight now, so Mira's player isn't sent it.
        var playerRound2 = await _player.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        Assert.Equal(["Mira"], playerRound2.Combatants.Select(c => c.CharacterName));
        var gmRound2 = await _gm.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        Assert.Equal(new PositionDto(2, 11), gmRound2.Combatants.Single(c => c.Id == ids["Near Goblin"]).Position);

        // Nothing the player received since the encounter started names the far goblin, anywhere in the raw frames.
        var sinceStart = _player.Events.SkipWhile(e => e.Name != Events.EncounterStarted).ToList();
        Assert.Contains(sinceStart, e => e.Name == Events.ResolutionCompleted);
        Assert.DoesNotContain(sinceStart, e => e.Payload.GetRawText().Contains(ids["Far Goblin"]) || e.Payload.GetRawText().Contains("Far Goblin"));

        ContractShape.AssertEventsMatch(_gm.Events);
        ContractShape.AssertEventsMatch(_player.Events);
    }

    [Fact]
    public async Task A_hidden_monster_is_sent_only_to_the_GM_even_inside_the_players_vision()
    {
        // 3C PR 4 (SPRINT_3C H2, H10): the near goblin stands 4 cells from Mira (vision 8) but is Hidden.
        var (joinCode, ids) = await StartFoggedEncounterAsync(ai: false, nearHidden: true);

        // Staged Hidden: the lobby announcement went to the GM only.
        Assert.DoesNotContain(_player.All<MonsterAddedPayload>(Events.MonsterAdded), m => m.Monster.CharacterName == "Near Goblin");
        Assert.True(_gm.All<MonsterAddedPayload>(Events.MonsterAdded).Single(m => m.Monster.CharacterName == "Near Goblin").Monster.IsHidden);

        var gmStarted = _gm.All<EncounterStartedPayload>(Events.EncounterStarted).Single();
        Assert.True(gmStarted.Combatants.Single(c => c.CharacterName == "Near Goblin").IsHidden);
        var playerStarted = await _player.NextAsync<EncounterStartedPayload>(Events.EncounterStarted);
        Assert.Equal(["Mira"], playerStarted.Combatants.Select(c => c.CharacterName));
        var playerPlanning = await _player.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        Assert.Equal(["Mira"], playerPlanning.Combatants.Select(c => c.CharacterName));

        await _player.InvokeAsync(Methods.PlanAction, joinCode,
            new PlannedActionArray([new PlannedActionEntry("ranged_attack", null, ids["Near Goblin"])]), null);
        Assert.Equal("Unknown target.", (await _player.NextAsync<ActionRejectedPayload>(Events.ActionRejected)).Reason);

        var sinceStart = _player.Events.SkipWhile(e => e.Name != Events.EncounterStarted).ToList();
        Assert.DoesNotContain(sinceStart, e => e.Payload.GetRawText().Contains(ids["Near Goblin"]));
        ContractShape.AssertEventsMatch(_gm.Events);
        ContractShape.AssertEventsMatch(_player.Events);
    }

    private static async Task<List<string>> WaitForLockInsAsync(HubClient client, int count)
    {
        var names = new List<string>();
        for (var i = 0; i < count; i++)
            names.Add((await client.NextAsync<PlayerLockedInPayload>(Events.PlayerLockedIn)).CharacterName);
        return names;
    }
}
