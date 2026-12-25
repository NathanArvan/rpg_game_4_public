using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RpgGame.Api.Contracts.Battles;
using RpgGame.Api.Contracts.Campaigns;
using RpgGame.Api.Contracts.Characters;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Models;
using RpgGame.Api.Services;
using RpgGame.Infrastructure.Data;
using static RpgGame.Api.Contracts.Hub.HubEvents;

namespace RpgGame.Api.IntegrationTests.Hub;

/// <summary>
/// H2.1 PR 4 (SPRINT_H2_1 R1–R7) over the real hub, Postgres and Redis: a battle's result is written back to the characters
/// exactly once, a round is resolved once whatever triggers it, and a player who reconnects gets back into the battle.
/// </summary>
[Collection(ApiCollection.Name)]
public class ResultsAndRejoinHubTests(ApiFactory api) : IAsyncLifetime
{
    private HubClient _gm = null!;
    private HubClient _mira = null!;
    private HubClient _bram = null!;
    private readonly List<HubClient> _extra = [];

    public async Task InitializeAsync()
    {
        _gm = await HubClient.ConnectNewUserAsync(api);
        _mira = await HubClient.ConnectNewUserAsync(api);
        _bram = await HubClient.ConnectNewUserAsync(api);
    }

    public async Task DisposeAsync()
    {
        foreach (var c in _extra.Append(_gm).Append(_mira).Append(_bram)) await c.DisposeAsync();
    }

    private static PlannedActionArray Queue(params PlannedActionEntry[] actions) => new(actions);
    private static PlannedActionEntry Melee(string targetId) => new("melee_attack", null, targetId);
    private static PlannedActionEntry Move(int x, int y) => new("move", new PositionDto(x, y), null);

    private async Task<string> NewSessionAsync()
    {
        using var http = _gm.Http(api);
        var campaign = await (await http.PostAsJsonAsync("/api/campaigns", new CreateCampaignRequest("Results IT")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CreateCampaignResponse>();
        var session = await (await http.PostAsync($"/api/campaigns/{campaign!.Id}/sessions", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<StartSessionResponse>();
        await _gm.InvokeAsync(Methods.JoinSession, session!.JoinCode, "GM", null);
        return session.JoinCode;
    }

    private async Task<CharacterDto> CreateAsync(HubClient player, string name, string classId)
    {
        using var http = player.Http(api);
        return (await (await http.PostAsJsonAsync("/api/characters", new CreateCharacterRequest(name, classId)))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CharacterDto>())!;
    }

    private async Task<CharacterDto> GetAsync(HubClient player, Guid id)
    {
        using var http = player.Http(api);
        return (await http.GetFromJsonAsync<CharacterDto>($"/api/characters/{id}"))!;
    }

    /// <summary>
    /// A GM encounter (blank map, no fog) with Mira (Ranger) and Bram (Vanguard) against a manual Goblin, set up so the
    /// first round ends it: Mira at 7 HP next to the Goblin at 1 HP, Bram Downed.
    /// </summary>
    private async Task<(string JoinCode, Guid SessionId, Guid EncounterId, CharacterDto Mira, CharacterDto Bram, Dictionary<string, string> Ids)>
        OneRoundFromVictoryAsync()
    {
        var mira = await CreateAsync(_mira, "Mira", "ranger");
        var bram = await CreateAsync(_bram, "Bram", "vanguard");
        var joinCode = await NewSessionAsync();
        await _mira.InvokeAsync(Methods.JoinSession, joinCode, "Mira's player", mira.Id.ToString());
        await _bram.InvokeAsync(Methods.JoinSession, joinCode, "Bram's player", bram.Id.ToString());
        await _gm.InvokeAsync(Methods.AddMonster, joinCode, "Goblin", false, "grunt", false);
        await _gm.InvokeAsync(Methods.StartEncounter, joinCode, null, false, null);

        var started = await _mira.NextAsync<EncounterStartedPayload>(Events.EncounterStarted);
        await _mira.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        var ids = started.Combatants.ToDictionary(c => c.CharacterName, c => c.Id);
        var encounterId = Guid.Parse(started.EncounterId);
        var e = started.EncounterId;

        // The battle so far, straight into its live state: hurt, Downed, a goblin on its last legs next to Mira.
        await api.Redis.SetHpAsync(mira.Id.ToString(), 7);
        await api.Redis.SetHpAsync(bram.Id.ToString(), 0);
        await api.Redis.MarkDefeatedAsync(e, ids["Bram"]);
        await api.Redis.SetStatusAsync(e, ids["Bram"], new CombatantStatusEntry("downed", 2));
        await api.Redis.SetHpAsync(ids["Goblin"], 1);
        var map = (await api.Redis.GetMapAsync(e))!;
        var at = map.Positions[ids["Mira"]];
        map.Positions[ids["Goblin"]] = new Position(at.X, at.Y + 1);
        await api.Redis.SetMapAsync(e, map);

        var sessionId = await api.InScopeAsync(async sp =>
            (await sp.GetRequiredService<AppDbContext>().GameSessions.SingleAsync(s => s.JoinCode == joinCode)).Id);
        return (joinCode, sessionId, encounterId, mira, bram, ids);
    }

    [Fact]
    public async Task A_battles_result_lands_on_the_characters_and_the_next_battle_starts_from_it()
    {
        var (joinCode, _, encounterId, mira, bram, ids) = await OneRoundFromVictoryAsync();

        // Mira hits (d20 20) for 1: the Goblin falls and the party wins.
        api.Dice.Script(20, 1);
        await _mira.InvokeAsync(Methods.PlanAction, joinCode, Queue(Melee(ids["Goblin"])), null);
        await _mira.InvokeAsync(Methods.LockIn, joinCode);
        await _gm.InvokeAsync(Methods.LockInEnemies, joinCode);

        var ended = await _bram.NextAsync<EncounterEndedPayload>(Events.EncounterEnded);
        Assert.Equal(0, api.Dice.Remaining);
        Assert.Equal("party", ended.WinningSide);
        var injuredMax = bram.MaxHp - Math.Max(1, bram.MaxHp / 10);
        // In combatant order, which follows the order the players joined in Redis: compare by name.
        Assert.Equal(
            [
                new CharacterResultDto(bram.Id.ToString(), "Bram", bram.MaxHp, 1, injuredMax, 1, bram.MaxHp - injuredMax),
                new CharacterResultDto(mira.Id.ToString(), "Mira", mira.MaxHp, 7, mira.MaxHp, 0, 0),
            ],
            ended.Results.OrderBy(r => r.Name));

        // On the rows: Mira's HP, and Bram up with 1 HP and an injury.
        var miraAfter = await GetAsync(_mira, mira.Id);
        var bramAfter = await GetAsync(_bram, bram.Id);
        Assert.Equal((7, 0, mira.MaxHp), (miraAfter.CurrentHp, miraAfter.Injuries, miraAfter.MaxHp));
        Assert.Equal((1, 1, injuredMax), (bramAfter.CurrentHp, bramAfter.Injuries, bramAfter.MaxHp));
        Assert.Null(miraAfter.ActiveEncounterId);
        var results = await api.InScopeAsync(async sp => await sp.GetRequiredService<AppDbContext>().GameEvents
            .Where(ev => ev.EncounterId == encounterId && ev.EventType == "character_result").CountAsync());
        Assert.Equal(2, results);

        // The next battle starts them where this one left them.
        await _gm.InvokeAsync(Methods.AddMonster, joinCode, "Goblin", false, "grunt", false);
        await _gm.InvokeAsync(Methods.StartEncounter, joinCode, null, false, null);
        var next = await _mira.NextAsync<EncounterStartedPayload>(Events.EncounterStarted, p => p.EncounterId != encounterId.ToString());
        Assert.Equal((7, mira.MaxHp), next.Combatants.Where(c => c.CharacterName == "Mira").Select(c => (c.CurrentHp, c.MaxHp)).Single());
        Assert.Equal((1, injuredMax), next.Combatants.Where(c => c.CharacterName == "Bram").Select(c => (c.CurrentHp, c.MaxHp)).Single());

        ContractShape.AssertEventsMatch(_mira.Events);
        ContractShape.AssertEventsMatch(_bram.Events);
    }

    [Fact]
    public async Task The_party_retreats_the_escaped_unhurt_and_the_downed_left_behind()
    {
        // SPRINT_H2_2 E4–E8. Players start on row 0, an edge. The Goblin waits (both unplanned monsters defend).
        var (joinCode, _, encounterId, mira, bram, _) = await OneRoundFromVictoryAsync();
        await _mira.InvokeAsync(Methods.PlanAction, joinCode, Queue(new PlannedActionEntry("escape", null, null)), null);
        await _mira.InvokeAsync(Methods.LockIn, joinCode);
        await _gm.InvokeAsync(Methods.LockInEnemies, joinCode);

        var round = await _bram.NextAsync<ResolutionPayload>(Events.ResolutionCompleted);
        Assert.Equal(["Mira escapes off the map"], round.Ticks.SelectMany(t => t.Escapes ?? []).Select(e => e.FeedText));
        Assert.Equal("escaped", round.UpdatedCombatants.Single(c => c.CharacterName == "Mira").Status);
        Assert.Empty(round.DefeatedCombatantIds);

        var ended = await _bram.NextAsync<EncounterEndedPayload>(Events.EncounterEnded);
        Assert.Equal("retreat", ended.WinningSide);
        var results = ended.Results.ToDictionary(r => r.Name);
        Assert.Equal((7, 0, false), (results["Mira"].HpAfter, results["Mira"].InjuriesGained, results["Mira"].LeftBehind));
        Assert.Equal((1, 2, true), (results["Bram"].HpAfter, results["Bram"].InjuriesGained, results["Bram"].LeftBehind));
        Assert.Equal((7, 0), ((await GetAsync(_mira, mira.Id)).CurrentHp, (await GetAsync(_mira, mira.Id)).Injuries));
        Assert.Equal((1, 2), ((await GetAsync(_bram, bram.Id)).CurrentHp, (await GetAsync(_bram, bram.Id)).Injuries));

        using var http = _mira.Http(api);
        var report = await http.GetFromJsonAsync<BattleReportDto>($"/api/battles/{encounterId}");
        Assert.Equal(("retreat", "escaped"), (report!.WinningSide, report.Combatants.Single(c => c.Name == "Mira").Status));
        ContractShape.AssertEventsMatch(_bram.Events);
    }

    [Fact]
    public async Task An_escaped_combatant_stays_gone_and_a_rejoin_says_so()
    {
        // Bram is up this time: Mira leaves, the battle goes on.
        var (joinCode, _, encounterId, _, bram, ids) = await OneRoundFromVictoryAsync();
        await api.Redis.SetHpAsync(bram.Id.ToString(), bram.MaxHp);
        await api.Redis.ReviveAsync(encounterId.ToString(), ids["Bram"]);
        await _mira.InvokeAsync(Methods.PlanAction, joinCode, Queue(new PlannedActionEntry("escape", null, null)), null);
        await _mira.InvokeAsync(Methods.LockIn, joinCode);
        await _bram.InvokeAsync(Methods.PlanAction, joinCode, Queue(new PlannedActionEntry("defend", null, null)), null);
        await _bram.InvokeAsync(Methods.LockIn, joinCode);
        await _gm.InvokeAsync(Methods.LockInEnemies, joinCode);

        var next = await _gm.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted, p => p.RoundNumber == 2);
        Assert.Equal((true, "escaped"), next.Combatants.Where(c => c.Id == ids["Mira"]).Select(c => (c.IsDefeated, c.Status)).Single());
        Assert.False((await api.Redis.GetMapAsync(encounterId.ToString()))!.Positions.ContainsKey(ids["Mira"]));

        var back = await _mira.InvokeAsync<RejoinSessionResult>(Methods.RejoinSession, joinCode);
        Assert.Equal("escaped", back.Encounter!.Planning.Combatants.Single(c => c.Id == ids["Mira"]).Status);
        Assert.False(back.Encounter.Started.Map.Positions.ContainsKey(ids["Mira"]));

        // Nobody can plan for her or aim at her any more.
        await _mira.InvokeAsync(Methods.PlanAction, joinCode, Queue(new PlannedActionEntry("defend", null, null)), null);
        Assert.Contains("left the battle", (await _mira.NextAsync<ActionRejectedPayload>(Events.ActionRejected)).Reason);
        await _gm.InvokeAsync(Methods.PlanEnemyAction, joinCode, ids["Goblin"], Queue(Melee(ids["Mira"])));
        Assert.Contains("left the battle", (await _gm.NextAsync<ActionRejectedPayload>(Events.ActionRejected)).Reason);
    }

    [Fact]
    public async Task A_round_ending_the_battle_and_the_GM_abandoning_it_at_once_end_it_once()
    {
        var (joinCode, sessionId, encounterId, mira, bram, ids) = await OneRoundFromVictoryAsync();
        api.Dice.Script(20, 1);
        await _mira.InvokeAsync(Methods.PlanAction, joinCode, Queue(Melee(ids["Goblin"])), null);
        await _mira.InvokeAsync(Methods.LockIn, joinCode);
        await api.Redis.AddLockedInAsync(encounterId.ToString(), ids["Goblin"]);

        // The last trigger of the round, and the GM's ⏹ End encounter, together.
        await Task.WhenAll(
            api.InScopeAsync(async sp =>
            {
                await sp.GetRequiredService<IRoundOrchestrator>().ResolveAndAdvanceAsync(encounterId, sessionId);
                return 0;
            }),
            _gm.InvokeAsync(Methods.AbandonEncounter, joinCode));

        var ended = await _mira.NextAsync<EncounterEndedPayload>(Events.EncounterEnded);
        await Task.Delay(300);
        Assert.Single(_mira.All<EncounterEndedPayload>(Events.EncounterEnded));

        var miraAfter = await GetAsync(_mira, mira.Id);
        var bramAfter = await GetAsync(_bram, bram.Id);
        var resultEvents = await api.InScopeAsync(async sp => await sp.GetRequiredService<AppDbContext>().GameEvents
            .Where(ev => ev.EncounterId == encounterId && ev.EventType == "character_result").CountAsync());
        var endedEvents = await api.InScopeAsync(async sp => await sp.GetRequiredService<AppDbContext>().GameEvents
            .Where(ev => ev.EncounterId == encounterId && ev.EventType == "encounter_ended").CountAsync());
        Assert.Equal(1, endedEvents);
        // One battle report, by whoever ended it (SPRINT_H2_2B P2).
        var report = await api.InScopeAsync(async sp => await sp.GetRequiredService<AppDbContext>().BattleReports
            .Where(r => r.EncounterId == encounterId).Select(r => r.WinningSide).ToListAsync());
        Assert.True(report.Count == 0 && ended.WinningSide == "abandoned" || report.SequenceEqual([ended.WinningSide]));
        if (ended.WinningSide == "abandoned")
        {
            // The GM won the race: the battle didn't count.
            Assert.Empty(ended.Results);
            Assert.Equal((mira.MaxHp, 0), (miraAfter.CurrentHp, bramAfter.Injuries));
            Assert.Equal(0, resultEvents);
        }
        else
        {
            // The round won it: written back once, and the GM was told there was nothing left to end.
            Assert.Equal("party", ended.WinningSide);
            Assert.Equal((7, 1), (miraAfter.CurrentHp, bramAfter.Injuries));
            Assert.Equal(2, resultEvents);
            Assert.Equal("There's no battle to end.", (await _gm.NextAsync<ActionRejectedPayload>(Events.ActionRejected)).Reason);
        }
    }

    [Fact]
    public async Task Two_endings_of_one_encounter_write_its_result_back_once()
    {
        var (_, _, encounterId, _, bram, _) = await OneRoundFromVictoryAsync();

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => api.InScopeAsync(sp =>
            sp.GetRequiredService<IEncounterService>().EndEncounterAsync(encounterId, "party", 1))));

        Assert.Single(outcomes, o => o is not null);
        Assert.Equal(1, (await GetAsync(_bram, bram.Id)).Injuries);
    }

    [Fact]
    public async Task Two_triggers_for_one_round_resolve_it_once()
    {
        var battle = await _gm.InvokeAsync<QuickBattleStartedResult>(Methods.StartQuickBattle, "it-walls", false);
        var started = await _gm.NextAsync<EncounterStartedPayload>(Events.EncounterStarted);
        await _gm.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted, p => p.RoundNumber == 1);
        var hero = started.Combatants.Single(c => c.CharacterName == "Hero").Id;
        await _gm.InvokeAsync(Methods.PlanAction, battle.JoinCode, Queue(Move(5, 2)), hero);
        var encounterId = Guid.Parse(started.EncounterId);

        // Say the timer fires as Force Resolve comes in: both run the post-lock-in flow for round 1.
        await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => api.InScopeAsync(async sp =>
        {
            await sp.GetRequiredService<IRoundOrchestrator>().ResolveAndAdvanceAsync(encounterId, battle.GameSessionId);
            return 0;
        })));

        await _gm.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted, p => p.RoundNumber == 2);
        await Task.Delay(300);
        Assert.Single(_gm.All<ResolutionPayload>(Events.ResolutionCompleted));
        Assert.Single(_gm.All<AllLockedInPayload>(Events.AllLockedIn));
        Assert.Single(_gm.All<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted), p => p.RoundNumber == 2);
        var active = await api.Redis.GetActiveEncounterAsync(battle.GameSessionId.ToString());
        Assert.Equal(("planning", 2), (active!.RoundPhase, active.RoundNumber));
        var moves = await api.InScopeAsync(async sp => await sp.GetRequiredService<AppDbContext>().GameEvents
            .Where(ev => ev.EncounterId == encounterId && ev.EventType == "movement").CountAsync());
        Assert.Equal(1, moves);

        // Rejoining the Quick Battle: the player view, with its preset.
        var again = await HubClient.ReconnectAsync(api, _gm);
        _extra.Add(again);
        var rejoined = await again.InvokeAsync<RejoinSessionResult>(Methods.RejoinSession, battle.JoinCode);
        Assert.Equal(("it-walls", false, 2), (rejoined.QuickBattlePresetId, rejoined.IsGm, rejoined.Encounter!.Planning.RoundNumber));
    }

    [Fact]
    public async Task A_player_who_reconnects_gets_back_into_planning_seeing_only_what_they_saw()
    {
        var mira = await CreateAsync(_mira, "Mira", "mystic");
        var joinCode = await NewSessionAsync();
        await _mira.InvokeAsync(Methods.JoinSession, joinCode, "Mira's player", mira.Id.ToString());
        await _gm.InvokeAsync(Methods.AddMonster, joinCode, "Near Goblin", false, "grunt", false);
        await _gm.InvokeAsync(Methods.AddMonster, joinCode, "Far Goblin", false, "grunt", false);
        await _gm.InvokeAsync(Methods.StartEncounter, joinCode, "it-fog", true, null);
        var gmStarted = await _gm.NextAsync<EncounterStartedPayload>(Events.EncounterStarted);
        await _mira.NextAsync<PlanningPhaseStartedPayload>(Events.PlanningPhaseStarted);
        var ids = gmStarted.Combatants.ToDictionary(c => c.CharacterName, c => c.Id);
        var plan = Queue(Move(3, 3));
        await _mira.InvokeAsync(Methods.PlanAction, joinCode, plan, null);
        await _gm.InvokeAsync(Methods.PlanEnemyAction, joinCode, ids["Far Goblin"], Queue(Move(2, 18)));

        // The page reloads: a new connection, in no group yet.
        var again = await HubClient.ReconnectAsync(api, _mira);
        _extra.Add(again);
        var raw = await again.InvokeAsync<JsonElement>(Methods.RejoinSession, joinCode);
        Assert.Empty(ContractShape.Check(raw, "RejoinSessionResult", ContractShape.Shipped));
        Assert.DoesNotContain("Far Goblin", raw.GetRawText());
        Assert.DoesNotContain(ids["Far Goblin"], raw.GetRawText());

        var rejoined = raw.Deserialize<RejoinSessionResult>(HubClient.Json)!;
        Assert.Equal((joinCode, false, (string?)null), (rejoined.JoinCode, rejoined.IsGm, rejoined.QuickBattlePresetId));
        var snapshot = rejoined.Encounter!;
        Assert.Equal(("planning", 1, true), (snapshot.RoundPhase, snapshot.Planning.RoundNumber, snapshot.Started.FogOfWar));
        Assert.Equal(["Mira", "Near Goblin"], snapshot.Started.Combatants.Select(c => c.CharacterName).Order());
        Assert.Equal(["Mira", "Near Goblin"], snapshot.Planning.Combatants.Select(c => c.CharacterName).Order());
        Assert.Equal(2, snapshot.Started.Map.Positions.Count);
        Assert.NotNull(snapshot.PlanningTimerExpiresAt);
        Assert.InRange(snapshot.Planning.PlanningTimerDurationSeconds, 1, 300);
        Assert.Equal(plan.Actions, snapshot.MyPlans[ids["Mira"]].Actions);
        Assert.Single(snapshot.MyPlans); // never the GM's monsters
        Assert.Contains(rejoined.Players, p => p.DisplayName == "Mira's player");

        // The new connection is back in the session's groups: it hears its own lock-in.
        await again.InvokeAsync(Methods.LockIn, joinCode);
        Assert.Equal("Mira", (await again.NextAsync<PlayerLockedInPayload>(Events.PlayerLockedIn)).CharacterName);

        // The GM rejoins seeing everything, with the lock-in and their plan.
        var gmAgain = await HubClient.ReconnectAsync(api, _gm);
        _extra.Add(gmAgain);
        var gmView = await gmAgain.InvokeAsync<RejoinSessionResult>(Methods.RejoinSession, joinCode);
        Assert.True(gmView.IsGm);
        Assert.Equal(3, gmView.Encounter!.Started.Combatants.Count);
        Assert.Equal(["Mira"], gmView.Encounter.LockedInNames);
        Assert.Equal([ids["Far Goblin"]], gmView.Encounter.MyPlans.Keys);
    }

    [Fact]
    public async Task Rejoining_with_no_battle_on_returns_the_session_alone_and_a_stranger_is_refused()
    {
        var joinCode = await NewSessionAsync();

        var gmView = await _gm.InvokeAsync<RejoinSessionResult>(Methods.RejoinSession, joinCode);
        Assert.True(gmView.IsGm);
        Assert.Null(gmView.Encounter);

        var refused = await Assert.ThrowsAsync<Microsoft.AspNetCore.SignalR.HubException>(() =>
            _mira.InvokeAsync<RejoinSessionResult>(Methods.RejoinSession, joinCode));
        Assert.Contains("You aren't in this session.", refused.Message);
    }
}
