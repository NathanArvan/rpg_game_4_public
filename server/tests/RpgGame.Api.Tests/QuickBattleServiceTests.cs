using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RpgGame.Api.Models;
using RpgGame.Api.QuickBattle;
using RpgGame.Api.Services;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;

namespace RpgGame.Api.Tests;

public class QuickBattleServiceTests
{
    private readonly AppDbContext _db = new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private readonly Mock<IRedisGameState> _redis = new();
    private ActiveEncounterEntry? _active;
    private MapEntry? _map;
    private readonly Dictionary<string, (int Hp, string Profile)> _seeded = [];

    public QuickBattleServiceTests()
    {
        _redis.Setup(r => r.SetActiveEncounterAsync(It.IsAny<string>(), It.IsAny<ActiveEncounterEntry>()))
            .Callback<string, ActiveEncounterEntry>((_, e) => _active = e).Returns(Task.CompletedTask);
        _redis.Setup(r => r.SetMapAsync(It.IsAny<string>(), It.IsAny<MapEntry>()))
            .Callback<string, MapEntry>((_, m) => _map = m).Returns(Task.CompletedTask);
        _redis.Setup(r => r.SeedCharacterLiveStateAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>()))
            .Callback<string, int, string>((key, hp, profile) => _seeded[key] = (hp, profile)).Returns(Task.CompletedTask);
    }

    private QuickBattleService Service() =>
        new(_db, _redis.Object, BattlePresetCatalog.FromAppDirectory(TestProfiles.Catalog), NullLogger<QuickBattleService>.Instance);

    [Fact]
    public void ListPresets_ReturnsShippedPresetsInMenuOrder()
    {
        var presets = Service().ListPresets();
        Assert.Equal("skirmish", presets[0].Id);
        Assert.Contains(presets, p => p.Id == "training-dummy");
    }

    [Fact]
    public async Task Start_CreatesCampaignWithCallerAsGm_SessionAndEncounter()
    {
        var r = await Service().StartAsync("user-1", "skirmish");

        var member = await _db.CampaignMembers.SingleAsync();
        Assert.Equal(("user-1", CampaignRole.Gm, r.Session.CampaignId), (member.UserId, member.Role, member.CampaignId));
        var session = await _db.GameSessions.SingleAsync();
        Assert.Equal((r.Session.GameSessionId, r.Session.JoinCode), (session.Id, session.JoinCode));
        Assert.Equal(6, session.JoinCode.Length);
        var encounter = await _db.Encounters.Include(e => e.Combatants).SingleAsync();
        Assert.Equal(session.Id, encounter.GameSessionId);
        Assert.Equal(6, encounter.Combatants.Count);
        Assert.Equal("skirmish", r.Session.PresetId);
    }

    [Fact]
    public async Task Start_NumbersCombatantsInThePresetsOrder()
    {
        await Service().StartAsync("user-1", "skirmish");

        var names = await _db.EncounterCombatants.OrderBy(c => c.SortOrder).Select(c => c.CharacterName).ToListAsync();
        Assert.Equal(["Bruiser", "Skirmisher", "Scout", "Goblin 1", "Goblin 2", "Goblin 3"], names);
        Assert.Equal([0, 1, 2, 3, 4, 5], await _db.EncounterCombatants.OrderBy(c => c.SortOrder).Select(c => c.SortOrder).ToListAsync());
    }

    [Fact]
    public async Task Start_PartyIsTheCallers_EnemiesAreAi_StatsComeFromThePreset()
    {
        await Service().StartAsync("user-1", "skirmish");

        var combatants = await _db.EncounterCombatants.ToListAsync();
        Assert.All(combatants, c => Assert.Equal("user-1", c.UserId));
        Assert.All(combatants, c => Assert.Null(c.CharacterId));

        var bruiser = combatants.Single(c => c.CharacterName == "Bruiser");
        Assert.Equal(("player", false), (bruiser.CombatantType, bruiser.IsAiControlled));
        Assert.Equal(("bruiser", 24, 4, 8, "d8"),
            (bruiser.Profile!.ProfileId, bruiser.Profile.MaxHp, bruiser.Profile.MovementRange, bruiser.Profile.Speed, bruiser.Profile.BaseDamage));
        var goblin = combatants.Single(c => c.CharacterName == "Goblin 1");
        Assert.Equal(("monster", true, "grunt", 10), (goblin.CombatantType, goblin.IsAiControlled, goblin.Profile!.ProfileId, goblin.Profile.MaxHp));
        // Each row owns its own copy: changing one goblin's values doesn't touch another's.
        Assert.NotSame(goblin.Profile, combatants.Single(c => c.CharacterName == "Goblin 2").Profile);
    }

    [Fact]
    public async Task Start_StoresTheWholeProfile_IncludingApDownsAndAbilities()
    {
        // Regression: the stored copy used to drop MaxAp and CanBeDowned (and would have dropped abilities).
        await Service().StartAsync("user-1", "abilities");

        var combatants = await _db.EncounterCombatants.ToListAsync();
        var skirmisher = combatants.Single(c => c.CharacterName == "Skirmisher").Profile!;
        Assert.Equal(5, skirmisher.MaxAp);
        var bruiser = combatants.Single(c => c.CharacterName == "Bruiser").Profile!;
        Assert.Equal(["power_strike", "cleave"], bruiser.Abilities!.Select(a => a.Id));
        Assert.Equal(["twin_shot", "dash", "firebolt"], combatants.Single(c => c.CharacterName == "Scout").Profile!.Abilities!.Select(a => a.Id));

        await Service().StartAsync("user-2", "rescue");
        var archer = (await _db.EncounterCombatants.ToListAsync()).Single(c => c.CharacterName == "Archer").Profile!;
        Assert.Equal(1, archer.Dodge);
    }

    [Fact]
    public async Task Start_ConditionsPreset_StoresConditionAbilitiesWithTheirConditions()
    {
        await Service().StartAsync("user-1", "conditions");

        var combatants = await _db.EncounterCombatants.ToListAsync();
        var scout = combatants.Single(c => c.CharacterName == "Scout").Profile!;
        var mark = scout.Abilities!.Single(a => a.Id == "mark");
        Assert.Equal(["marked", "exposed"], mark.Effects.Select(e => e.Condition!.Id));
        var shaman = combatants.Single(c => c.CharacterName == "Shaman").Profile!;
        Assert.Equal(2, shaman.Abilities!.Single(a => a.Id == "battle_cry").Effects[0].Condition!.Modifiers.DamageDealt);
    }

    [Fact]
    public async Task Start_ControlPreset_StoresStunRootSlowAndHasteAbilities()
    {
        await Service().StartAsync("user-1", "control");

        var combatants = await _db.EncounterCombatants.ToListAsync();
        AbilityValues Ability(string who, string id) => combatants.Single(c => c.CharacterName == who).Profile!.Abilities!.Single(a => a.Id == id);
        var bash = Ability("Bruiser", "shield_bash");
        Assert.Equal(("stunned", 0), (bash.Effects[1].Condition!.Id, bash.Effects[1].Duration));
        Assert.Equal(("stunned", 1), (Ability("Shaman", "hex").Effects[0].Condition!.Id, Ability("Shaman", "hex").Effects[0].Duration));
        Assert.Equal(["move"], Ability("Scout", "entangle").Effects[0].Condition!.Modifiers.Blocks);
        Assert.Equal(-2, Ability("Goblin 1", "hamstring").Effects[1].Condition!.Modifiers.Movement);
        Assert.Equal(1, Ability("Skirmisher", "haste").Effects[0].Condition!.Modifiers.Ap);
    }

    [Fact]
    public async Task Start_ReactionsPreset_StartsWithEveryoneMakingOpportunityAttacks()
    {
        // 3B.6 PR 1: nobody in the Reactions battle has the override, so stored values stay null (= yes).
        await Service().StartAsync("user-1", "reactions");

        var combatants = await _db.EncounterCombatants.ToListAsync();
        Assert.Equal(7, combatants.Count);
        Assert.All(combatants, c => Assert.Null(c.Profile!.OpportunityAttacks));
    }

    [Fact]
    public async Task Start_ReactionsPreset_GivesOutPreparedReactions()
    {
        // 3B.6 PR 2: the Bruiser and the Brute Brace, the Scout and the Goblin Archer Overwatch; snapshots carry the trigger.
        // PR 3: the Bruiser also Intercepts, the Skirmisher and the Brute Parry.
        await Service().StartAsync("user-1", "reactions");

        var combatants = await _db.EncounterCombatants.ToListAsync();
        string[] Prepared(string name) => combatants.Single(c => c.CharacterName == name).Profile!.Abilities
            .Where(a => a.Activation == "prepared").Select(a => a.Id).ToArray();
        Assert.Equal(["brace", "intercept"], Prepared("Bruiser"));
        Assert.Equal(["brace", "parry"], Prepared("Brute"));
        Assert.Equal(["overwatch"], Prepared("Scout"));
        Assert.Equal(["overwatch"], Prepared("Goblin Archer"));
        Assert.Equal(["parry"], Prepared("Skirmisher"));
        var parry = combatants.Single(c => c.CharacterName == "Skirmisher").Profile!.Abilities.Single(a => a.Id == "parry");
        Assert.Equal(("attacked", "melee", 4), (parry.Trigger!.Kind, parry.Trigger.AttackKind, parry.Effects.Single().Dodge));
        var overwatch = combatants.Single(c => c.CharacterName == "Scout").Profile!.Abilities.Single(a => a.Id == "overwatch");
        Assert.Equal(("enemy_moves_within", 6), (overwatch.Trigger!.Kind, overwatch.Trigger.Range));
        Assert.Equal(2, combatants.Single(c => c.CharacterName == "Goblin Archer").Profile!.RangedAccuracy);
    }

    [Fact]
    public async Task Start_SeedsMapHpAndAnActiveEncounterWithTheTimerOff()
    {
        var r = await Service().StartAsync("user-1", "skirmish");
        var bruiser = await _db.EncounterCombatants.SingleAsync(c => c.CharacterName == "Bruiser");
        var bruiserId = bruiser.Id.ToString();

        Assert.False(_active!.PlanningTimerEnabled);
        Assert.Equal(6, _active.Combatants.Count);
        Assert.Equal(new Position(8, 2), _map!.Positions[bruiserId]);
        Assert.Equal(24, _seeded[bruiserId].Hp); // keyed by combatant ID: there's no character

        Assert.Equal(0, r.Encounter.PlanningPayload.PlanningTimerDurationSeconds);
        var dto = r.Encounter.Payload.Combatants.Single(c => c.Id == bruiserId);
        Assert.Equal((24, 24), (dto.CurrentHp, dto.MaxHp));
        Assert.Equal(("bruiser", "Bruiser", 4), (dto.ProfileId, dto.ProfileName, dto.MovementRange));
        Assert.Equal("bruiser", _seeded[bruiserId].Profile); // character:live records the profile id
        Assert.True(r.Encounter.Payload.Combatants.Single(c => c.CharacterName == "Goblin 1").IsAiControlled);
    }

    [Fact]
    public async Task Start_OpenFieldPreset_SeedsA48By32Map()
    {
        // 3M.1: the map size comes from the preset's "grid" and reaches the client on EncounterStarted.
        var r = await Service().StartAsync("user-1", "open-field");

        Assert.Equal((48, 32), (_map!.GridWidth, _map.GridHeight));
        Assert.Equal((48, 32), (r.Encounter.Payload.Map.GridWidth, r.Encounter.Payload.Map.GridHeight));
        Assert.All(_map.Positions.Values, p => Assert.True(p.X is >= 0 and < 48 && p.Y is >= 0 and < 32));
    }

    [Fact]
    public async Task Start_FarmsteadPreset_SnapshotsTheMapFile()
    {
        // 3M.2: a preset on a map file copies its id and terrain into Redis, the encounter row and EncounterStarted.
        var r = await Service().StartAsync("user-1", "farmstead");

        Assert.Equal(("farmstead", 24, 20), (_map!.MapId, _map.GridWidth, _map.GridHeight));
        Assert.Equal(20, _map.Terrain!.Count);
        Assert.Contains(_map.Terrain, row => row.Contains('#'));
        Assert.Equal("farmstead", (await _db.Encounters.SingleAsync()).MapId);

        var map = r.Encounter.Payload.Map;
        Assert.Equal(("farmstead", "Farmstead"), (map.MapId, map.MapName));
        Assert.Equal(_map.Terrain, map.Terrain);
        Assert.Equal(["Floor", "Wall", "Rough ground", "Shallow water", "Thicket", "Deep water", "Chasm"], map.TerrainTypes.Select(t => t.Name));
        Assert.Empty(map.LeyPoints);
        Assert.Null(map.Heights);
    }

    [Fact]
    public async Task Start_BlankPreset_SendsAllFloorTerrain()
    {
        var r = await Service().StartAsync("user-1", "skirmish");

        Assert.Null(_map!.MapId);
        Assert.Null(_map.Terrain);
        Assert.Null(r.Encounter.Payload.Map.MapId);
        Assert.All(r.Encounter.Payload.Map.Terrain, row => Assert.Equal(new string('.', 20), row));
    }

    [Fact]
    public async Task Start_UnknownPreset_IsRejected()
    {
        var ex = await Assert.ThrowsAsync<GameActionException>(() => Service().StartAsync("user-1", "nope"));
        Assert.Contains("nope", ex.Message);
        Assert.Empty(_db.Campaigns);
    }
}
