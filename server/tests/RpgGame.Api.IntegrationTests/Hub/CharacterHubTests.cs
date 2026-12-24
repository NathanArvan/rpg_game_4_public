using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RpgGame.Api.Contracts.Campaigns;
using RpgGame.Api.Contracts.Characters;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Infrastructure.Data;
using static RpgGame.Api.Contracts.Hub.HubEvents;

namespace RpgGame.Api.IntegrationTests.Hub;

/// <summary>
/// Persistent characters over the real API (H2.1 PR 3, SPRINT_H2_1 P2–P6): created by class, built into the encounter at
/// their saved HP, kept to one active encounter, refused a rest mid-battle, and freed by the GM's ⏹ End encounter, which
/// writes nothing back.
/// </summary>
[Collection(ApiCollection.Name)]
public class CharacterHubTests(ApiFactory api) : IAsyncLifetime
{
    private HubClient _gm = null!;
    private HubClient _otherGm = null!;
    private HubClient _player = null!;

    public async Task InitializeAsync()
    {
        _gm = await HubClient.ConnectNewUserAsync(api);
        _otherGm = await HubClient.ConnectNewUserAsync(api);
        _player = await HubClient.ConnectNewUserAsync(api);
    }

    public async Task DisposeAsync()
    {
        await _gm.DisposeAsync();
        await _otherGm.DisposeAsync();
        await _player.DisposeAsync();
    }

    private async Task<string> NewSessionAsync(HubClient gm)
    {
        using var http = gm.Http(api);
        var campaign = await (await http.PostAsJsonAsync("/api/campaigns", new CreateCampaignRequest("Characters IT")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CreateCampaignResponse>();
        var session = await (await http.PostAsync($"/api/campaigns/{campaign!.Id}/sessions", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<StartSessionResponse>();
        await gm.InvokeAsync(Methods.JoinSession, session!.JoinCode, "GM", null);
        return session.JoinCode;
    }

    [Fact]
    public async Task A_character_is_built_from_its_class_starts_at_its_saved_HP_and_is_held_by_one_battle_until_the_GM_ends_it()
    {
        using var http = _player.Http(api);

        // Created by class: a level-1 Ranger at full HP, not in a battle.
        var created = await (await http.PostAsJsonAsync("/api/characters", new CreateCharacterRequest("Mira", "ranger")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CharacterDto>();
        Assert.Equal(("ranger", "Ranger", 1, 0, "Ranger 1"), (created!.ClassId, created.ClassName, created.Level, created.Injuries, created.Profile.Name));
        Assert.Equal(created.MaxHp, created.CurrentHp);
        Assert.Null(created.ActiveEncounterId);
        Assert.Contains(created.Traits, t => t.Id == "keen_eyes");

        // Hurt from an earlier battle (written straight to the row until PR 4 writes results back).
        await api.InScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var row = await db.Characters.SingleAsync(c => c.Id == created.Id);
            row.CurrentHp = 5;
            return await db.SaveChangesAsync();
        });

        var joinCode = await NewSessionAsync(_gm);
        await _player.InvokeAsync(Methods.JoinSession, joinCode, "Mira's player", created.Id.ToString());
        await _gm.InvokeAsync(Methods.AddMonster, joinCode, "Goblin", false, "grunt", false);
        await _gm.InvokeAsync(Methods.StartEncounter, joinCode, null, false, null);

        var started = await _player.NextAsync<EncounterStartedPayload>(Events.EncounterStarted);
        var mira = started.Combatants.Single(c => c.CharacterName == "Mira");
        Assert.Equal(("Ranger 1", "ranger", 5, created.MaxHp), (mira.ProfileName, mira.ProfileId, mira.CurrentHp, mira.MaxHp));
        Assert.Contains(mira.Traits!, t => t.Id == "keen_eyes");

        var during = await http.GetFromJsonAsync<CharacterDto>($"/api/characters/{created.Id}");
        Assert.Equal(Guid.Parse(started.EncounterId), during!.ActiveEncounterId);
        Assert.Equal(5, during.CurrentHp);

        // One active encounter (P5): another session can't take her, and she can't rest or be deleted mid-battle (P6).
        var otherJoinCode = await NewSessionAsync(_otherGm);
        var refused = await Assert.ThrowsAsync<HubException>(() =>
            _player.InvokeAsync(Methods.JoinSession, otherJoinCode, "Mira's player", created.Id.ToString()));
        Assert.Contains("Mira is still in a battle in another session.", refused.Message);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsync($"/api/characters/{created.Id}/rest", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.DeleteAsync($"/api/characters/{created.Id}")).StatusCode);

        // Only the GM ends it.
        await _player.InvokeAsync(Methods.AbandonEncounter, joinCode);
        var rejected = await _player.NextAsync<ActionRejectedPayload>(Events.ActionRejected);
        Assert.Equal("Only the GM can end the encounter.", rejected.Reason);

        await _gm.InvokeAsync(Methods.AbandonEncounter, joinCode);
        var ended = await _player.NextAsync<EncounterEndedPayload>(Events.EncounterEnded);
        Assert.Equal(("abandoned", Guid.Parse(started.EncounterId)), (ended.WinningSide, ended.EncounterId));
        Assert.Null(await api.Redis.GetActiveEncounterAsync((await SessionIdAsync(joinCode)).ToString()));

        // Nothing was written back, and she's free again.
        var after = await http.GetFromJsonAsync<CharacterDto>($"/api/characters/{created.Id}");
        Assert.Null(after!.ActiveEncounterId);
        Assert.Equal(5, after.CurrentHp);
        await _player.InvokeAsync(Methods.JoinSession, otherJoinCode, "Mira's player", created.Id.ToString());

        // The stopgap rest: full HP, no injuries.
        var rested = await (await http.PostAsync($"/api/characters/{created.Id}/rest", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CharacterDto>();
        Assert.Equal((rested!.MaxHp, 0), (rested.CurrentHp, rested.Injuries));
    }

    [Fact]
    public async Task Creating_a_character_needs_a_known_class_and_renaming_changes_only_the_name()
    {
        using var http = _player.Http(api);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await http.PostAsJsonAsync("/api/characters", new CreateCharacterRequest("Nobody", "bard"))).StatusCode);

        var created = await (await http.PostAsJsonAsync("/api/characters", new CreateCharacterRequest("Bram", "vanguard")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CharacterDto>();
        var renamed = await (await http.PutAsJsonAsync($"/api/characters/{created!.Id}", new UpdateCharacterRequest("Bram the Bold")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CharacterDto>();
        Assert.Equal(("Bram the Bold", "vanguard", "Vanguard 1"), (renamed!.Name, renamed.ClassId, renamed.Profile.Name));
    }

    [Fact]
    public async Task Unrelated_battles_can_all_start_at_the_same_moment()
    {
        var users = new List<HubClient>();
        try
        {
            // Several goes, since a clash needs the starts to overlap.
            for (var go = 0; go < 3; go++)
            {
                var starts = new List<(HubClient Gm, string JoinCode)>();
                for (var i = 0; i < 6; i++)
                {
                    var gm = await HubClient.ConnectNewUserAsync(api);
                    var player = await HubClient.ConnectNewUserAsync(api);
                    users.AddRange([gm, player]);
                    var joinCode = await NewSessionAsync(gm);
                    await JoinWithNewCharacterAsync(player, joinCode, $"Hero {go}-{i}");
                    starts.Add((gm, joinCode));
                }
                await Task.WhenAll(starts.Select(s => s.Gm.InvokeAsync(Methods.StartEncounter, s.JoinCode, null, false, null)));
            }
        }
        finally
        {
            foreach (var user in users) await user.DisposeAsync();
        }
    }

    [Fact]
    public async Task Two_battles_starting_at_once_cannot_both_take_the_same_character()
    {
        var first = await NewSessionAsync(_gm);
        var second = await NewSessionAsync(_otherGm);
        var characterId = await JoinWithNewCharacterAsync(_player, first, "Mira");
        await _player.InvokeAsync(Methods.JoinSession, second, "Mira's player", characterId.ToString());

        var results = await Task.WhenAll(TryStartAsync(_gm, first), TryStartAsync(_otherGm, second));

        Assert.Single(results, error => error is null);
        Assert.Contains("Mira is still in a battle in another session.", Assert.Single(results, error => error is not null));
        Assert.Equal(1, await ActiveBattlesOfAsync(characterId));
    }

    [Fact]
    public async Task Starting_the_same_session_twice_at_once_starts_one_battle()
    {
        var joinCode = await NewSessionAsync(_gm);
        var characterId = await JoinWithNewCharacterAsync(_player, joinCode, "Mira");

        // Two connections: one connection's calls run one after the other.
        await using var secondTab = await HubClient.ReconnectAsync(api, _gm);
        var results = await Task.WhenAll(TryStartAsync(_gm, joinCode), TryStartAsync(secondTab, joinCode));

        Assert.Single(results, error => error is null);
        Assert.Contains("An encounter is already active for this session.", Assert.Single(results, error => error is not null));
        Assert.Equal(1, await ActiveBattlesOfAsync(characterId));
    }

    private async Task<Guid> JoinWithNewCharacterAsync(HubClient player, string joinCode, string name)
    {
        using var http = player.Http(api);
        var character = await (await http.PostAsJsonAsync("/api/characters", new CreateCharacterRequest(name, "ranger")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<CharacterDto>();
        await player.InvokeAsync(Methods.JoinSession, joinCode, $"{name}'s player", character!.Id.ToString());
        return character.Id;
    }

    /// <summary>Null when the battle started, else why it was refused.</summary>
    private static async Task<string?> TryStartAsync(HubClient gm, string joinCode)
    {
        try { await gm.InvokeAsync(Methods.StartEncounter, joinCode, null, false, null); return null; }
        catch (HubException ex) { return ex.Message; }
    }

    private Task<int> ActiveBattlesOfAsync(Guid characterId) =>
        api.InScopeAsync(sp => sp.GetRequiredService<AppDbContext>().EncounterCombatants
            .CountAsync(c => c.CharacterId == characterId && c.Encounter.Status == RpgGame.Domain.Entities.EncounterStatus.Active));

    private Task<Guid> SessionIdAsync(string joinCode) =>
        api.InScopeAsync(async sp =>
            (await sp.GetRequiredService<AppDbContext>().GameSessions.SingleAsync(s => s.JoinCode == joinCode)).Id);
}
