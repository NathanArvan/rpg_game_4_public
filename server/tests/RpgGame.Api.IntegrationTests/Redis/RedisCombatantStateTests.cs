using RpgGame.Domain.Entities;
using RpgGame.Api.Models;
using StackExchange.Redis;

namespace RpgGame.Api.IntegrationTests.Redis;

/// <summary>Per-combatant state: live HP, defeated / status / revive (3B.5, 3B.3), cooldowns (3B.3) and conditions (3B.4).</summary>
[Collection(RedisCollection.Name)]
public class RedisCombatantStateTests(RedisFixture redis)
{
    private readonly IDatabase _db = redis.Db;

    // --- Live HP ---

    [Fact]
    public async Task Seeded_live_state_holds_hp_and_profile_in_the_character_live_hash()
    {
        var id = RedisFixture.NewId();

        await redis.State.SeedCharacterLiveStateAsync(id, 16, "skirmisher");

        Assert.Equal(16, await redis.State.GetCharacterHpAsync(id));
        Assert.Equal(RedisType.Hash, await _db.KeyTypeAsync($"character:live:{id}"));
        Assert.Equal("16", (string?)await _db.HashGetAsync($"character:live:{id}", "currentHp"));
        Assert.Equal("skirmisher", (string?)await _db.HashGetAsync($"character:live:{id}", "profile"));
    }

    [Fact]
    public async Task Hp_can_be_decremented_and_set()
    {
        var id = RedisFixture.NewId();
        await redis.State.SeedCharacterLiveStateAsync(id, 16, "skirmisher");

        Assert.Equal(11, await redis.State.DecrementHpAsync(id, 5));
        Assert.Equal(11, await redis.State.GetCharacterHpAsync(id));

        await redis.State.SetHpAsync(id, 3);
        Assert.Equal(3, await redis.State.GetCharacterHpAsync(id));
        Assert.Equal("skirmisher", (string?)await _db.HashGetAsync($"character:live:{id}", "profile"));
    }

    [Fact]
    public async Task Hp_of_an_unknown_combatant_reads_as_zero()
    {
        Assert.Equal(0, await redis.State.GetCharacterHpAsync(RedisFixture.NewId()));
    }

    // --- Defeated, status, revive ---

    [Fact]
    public async Task Defeated_is_a_set_per_encounter()
    {
        var encounterId = RedisFixture.NewId();

        Assert.False(await redis.State.IsDefeatedAsync(encounterId, "c1"));
        await redis.State.MarkDefeatedAsync(encounterId, "c1");

        Assert.True(await redis.State.IsDefeatedAsync(encounterId, "c1"));
        Assert.False(await redis.State.IsDefeatedAsync(encounterId, "c2"));
        Assert.False(await redis.State.IsDefeatedAsync(RedisFixture.NewId(), "c1"));
        Assert.Equal(RedisType.Set, await _db.KeyTypeAsync($"encounter:{encounterId}:defeated"));
    }

    [Theory]
    [InlineData("downed", 2, "downed:2")]
    [InlineData("stable", 0, "stable:0")]
    [InlineData("dead", 0, "dead:0")]
    [InlineData("escaped", 0, "escaped:0")]
    public async Task Status_round_trips_as_status_colon_rounds(string status, int rounds, string stored)
    {
        var encounterId = RedisFixture.NewId();

        await redis.State.SetStatusAsync(encounterId, "c1", new CombatantStatusEntry(status, rounds));

        Assert.Equal(new CombatantStatusEntry(status, rounds), await redis.State.GetStatusAsync(encounterId, "c1"));
        Assert.Equal(RedisType.Hash, await _db.KeyTypeAsync($"encounter:{encounterId}:status"));
        Assert.Equal(stored, (string?)await _db.HashGetAsync($"encounter:{encounterId}:status", "c1"));
    }

    [Fact]
    public async Task No_status_entry_reads_as_null()
    {
        Assert.Null(await redis.State.GetStatusAsync(RedisFixture.NewId(), "c1"));
    }

    [Fact]
    public async Task Revive_clears_both_the_defeated_set_and_the_status_entry()
    {
        var encounterId = RedisFixture.NewId();
        await redis.State.MarkDefeatedAsync(encounterId, "c1");
        await redis.State.SetStatusAsync(encounterId, "c1", new CombatantStatusEntry("downed", 1));
        await redis.State.MarkDefeatedAsync(encounterId, "c2");
        await redis.State.SetStatusAsync(encounterId, "c2", new CombatantStatusEntry("stable", 0));

        await redis.State.ReviveAsync(encounterId, "c1");

        Assert.False(await redis.State.IsDefeatedAsync(encounterId, "c1"));
        Assert.Null(await redis.State.GetStatusAsync(encounterId, "c1"));
        // Only the revived combatant is touched.
        Assert.True(await redis.State.IsDefeatedAsync(encounterId, "c2"));
        Assert.Equal(new CombatantStatusEntry("stable", 0), await redis.State.GetStatusAsync(encounterId, "c2"));
    }

    // --- Cooldowns ---

    [Fact]
    public async Task Cooldowns_round_trip_as_json_per_combatant()
    {
        var encounterId = RedisFixture.NewId();

        await redis.State.SetCooldownsAsync(encounterId, "c1", new Dictionary<string, int> { ["power_strike"] = 2, ["mend"] = 1 });

        Assert.Equal(new Dictionary<string, int> { ["power_strike"] = 2, ["mend"] = 1 },
            await redis.State.GetCooldownsAsync(encounterId, "c1"));
        Assert.Empty(await redis.State.GetCooldownsAsync(encounterId, "c2"));
        Assert.Equal(RedisType.Hash, await _db.KeyTypeAsync($"encounter:{encounterId}:cooldowns"));
        // Ability ids are kept as written (not camel-cased) — they're looked up by id.
        Assert.Equal("""{"power_strike":2,"mend":1}""", (string?)await _db.HashGetAsync($"encounter:{encounterId}:cooldowns", "c1"));
    }

    [Fact]
    public async Task Setting_no_cooldowns_removes_the_entry()
    {
        var encounterId = RedisFixture.NewId();
        await redis.State.SetCooldownsAsync(encounterId, "c1", new Dictionary<string, int> { ["cleave"] = 1 });

        await redis.State.SetCooldownsAsync(encounterId, "c1", new Dictionary<string, int>());

        Assert.Empty(await redis.State.GetCooldownsAsync(encounterId, "c1"));
        Assert.False(await _db.HashExistsAsync($"encounter:{encounterId}:cooldowns", "c1"));
    }

    // --- Intel (3C PR 3) ---

    [Fact]
    public async Task Intel_round_trips_as_a_json_list_per_viewer_key_and_is_cleared_with_the_encounter()
    {
        var encounterId = RedisFixture.NewId();
        var seen = new IntelEntry("g1", "Goblin", new Position(4, 1), 2, 0, "seen");
        var reported = new IntelEntry("g2", "Ogre", new Position(12, 6), 2, 1, "reported", "Kestrel");

        await redis.State.SetIntelAsync(encounterId, "user:u1", [seen, reported]);
        await redis.State.SetIntelAsync(encounterId, "party", [seen]);

        var all = await redis.State.GetIntelAsync(encounterId);
        Assert.Equal([seen, reported], all["user:u1"]);
        Assert.Equal([seen], all["party"]);
        Assert.Equal(RedisType.Hash, await _db.KeyTypeAsync($"encounter:{encounterId}:intel"));
        Assert.Contains("\"reporterName\":\"Kestrel\"", (string?)await _db.HashGetAsync($"encounter:{encounterId}:intel", "user:u1"));

        await redis.State.SetIntelAsync(encounterId, "party", []);
        Assert.False(await _db.HashExistsAsync($"encounter:{encounterId}:intel", "party"));

        await redis.State.ClearIntelAsync(encounterId);
        Assert.Empty(await redis.State.GetIntelAsync(encounterId));
    }

    // --- Hidden (3C PR 4) ---

    [Fact]
    public async Task Hidden_round_trips_as_a_set_and_an_empty_one_deletes_the_key()
    {
        var encounterId = RedisFixture.NewId();
        Assert.Empty(await redis.State.GetHiddenAsync(encounterId));

        await redis.State.SetHiddenAsync(encounterId, ["g1", "g2"]);
        Assert.Equal(["g1", "g2"], (await redis.State.GetHiddenAsync(encounterId)).Order());
        Assert.Equal(RedisType.Set, await _db.KeyTypeAsync($"encounter:{encounterId}:hidden"));

        await redis.State.SetHiddenAsync(encounterId, ["g2"]); // replaces, doesn't add
        Assert.Equal(["g2"], await redis.State.GetHiddenAsync(encounterId));

        await redis.State.SetHiddenAsync(encounterId, []);
        Assert.False(await _db.KeyExistsAsync($"encounter:{encounterId}:hidden"));
    }

    // --- Conditions (3B.4) ---

    private static ActiveConditionValues Marked(int roundsLeft) => new()
    {
        Condition = new ConditionValues
        {
            Id = "marked", Name = "Marked", Description = "Takes 2 extra damage.", Harmful = true, Tags = ["flame"],
            Modifiers = new ModifierValues { DamageTaken = new DamageTakenValues { Flat = 2, Tags = ["melee"] }, Blocks = ["move"] },
        },
        RoundsLeft = roundsLeft,
        SourceId = "kestrel",
    };

    [Fact]
    public async Task Conditions_round_trip_as_a_json_list_per_combatant()
    {
        var encounterId = RedisFixture.NewId();

        await redis.State.SetConditionsAsync(encounterId, "c1", [Marked(1)]);

        var back = Assert.Single(await redis.State.GetConditionsAsync(encounterId, "c1"));
        Assert.Equal(("marked", "Marked", "Takes 2 extra damage.", true, 1, "kestrel"),
            (back.Condition.Id, back.Condition.Name, back.Condition.Description, back.Condition.Harmful, back.RoundsLeft, back.SourceId));
        Assert.Equal((2, "melee"), (back.Condition.Modifiers.DamageTaken!.Flat, back.Condition.Modifiers.DamageTaken.Tags.Single()));
        Assert.Equal(["move"], back.Condition.Modifiers.Blocks);
        Assert.Empty(await redis.State.GetConditionsAsync(encounterId, "c2"));

        Assert.Equal(RedisType.Hash, await _db.KeyTypeAsync($"encounter:{encounterId}:conditions"));
        var json = (string?)await _db.HashGetAsync($"encounter:{encounterId}:conditions", "c1");
        Assert.StartsWith("""[{"condition":{"id":"marked","name":"Marked",""", json);
        Assert.EndsWith("\"roundsLeft\":1,\"sourceId\":\"kestrel\"}]", json);
    }

    [Fact]
    public async Task Setting_no_conditions_removes_the_entry()
    {
        var encounterId = RedisFixture.NewId();
        await redis.State.SetConditionsAsync(encounterId, "c1", [Marked(0)]);

        await redis.State.SetConditionsAsync(encounterId, "c1", []);

        Assert.Empty(await redis.State.GetConditionsAsync(encounterId, "c1"));
        Assert.False(await _db.HashExistsAsync($"encounter:{encounterId}:conditions", "c1"));
    }

    // --- Stamina (SPRINT_STAMINA_PROTOTYPE P3) ---

    [Fact]
    public async Task Stamina_round_trips_as_json_per_combatant_and_is_cleared_with_the_encounter()
    {
        var encounterId = RedisFixture.NewId();
        Assert.Empty(await redis.State.GetStaminaAsync(encounterId));

        await redis.State.SetStaminaAsync(encounterId, "c1", new StaminaEntry(7));
        await redis.State.SetStaminaAsync(encounterId, "c2", new StaminaEntry(-3, 2));

        var all = await redis.State.GetStaminaAsync(encounterId);
        Assert.Equal((new StaminaEntry(7), new StaminaEntry(-3, 2)), (all["c1"], all["c2"]));
        Assert.Equal("""{"stamina":-3,"steadyRounds":2}""", (string?)await _db.HashGetAsync($"encounter:{encounterId}:stamina", "c2"));

        await redis.State.ClearStaminaAsync(encounterId);
        Assert.False(await _db.KeyExistsAsync($"encounter:{encounterId}:stamina"));
    }
}
