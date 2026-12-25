using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Maps;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RpgGame.Api.Models;
using RpgGame.Api.Progression;
using RpgGame.Api.Services;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;

namespace RpgGame.Api.Tests;

public class EncounterServiceTests
{
    private static AppDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static async Task<(Guid sessionId, Guid campaignId)> SetupGmSession(
        AppDbContext db, string joinCode, string gmUserId)
    {
        var campaignId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        db.GameSessions.Add(new GameSession
        {
            Id = sessionId,
            CampaignId = campaignId,
            JoinCode = joinCode,
            StartedAt = DateTimeOffset.UtcNow,
        });
        db.CampaignMembers.Add(new CampaignMember
        {
            Id = Guid.NewGuid(),
            CampaignId = campaignId,
            UserId = gmUserId,
            Role = CampaignRole.Gm,
        });
        await db.SaveChangesAsync();
        return (sessionId, campaignId);
    }

    [Fact]
    public async Task StartEncounter_RejectsNonGmUser()
    {
        await using var db = CreateDb();
        var campaignId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        const string userId = "player-user";
        const string joinCode = "ABC123";

        db.GameSessions.Add(new GameSession
        {
            Id = sessionId,
            CampaignId = campaignId,
            JoinCode = joinCode,
            StartedAt = DateTimeOffset.UtcNow,
        });
        db.CampaignMembers.Add(new CampaignMember
        {
            Id = Guid.NewGuid(),
            CampaignId = campaignId,
            UserId = userId,
            Role = CampaignRole.Player,
        });
        await db.SaveChangesAsync();

        var mockRedis = new Mock<IRedisGameState>();
        var service = new EncounterService(db, mockRedis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);

        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.StartEncounterAsync(joinCode, userId));

        Assert.Contains("Only the GM", ex.Message);
    }

    [Fact]
    public async Task AddMonster_RejectsNonGmUser()
    {
        await using var db = CreateDb();
        var campaignId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        const string joinCode = "MON01";

        db.GameSessions.Add(new GameSession { Id = sessionId, CampaignId = campaignId, JoinCode = joinCode, StartedAt = DateTimeOffset.UtcNow });
        db.CampaignMembers.Add(new CampaignMember { Id = Guid.NewGuid(), CampaignId = campaignId, UserId = "player-1", Role = CampaignRole.Player });
        await db.SaveChangesAsync();

        var mockRedis = new Mock<IRedisGameState>();
        var service = new EncounterService(db, mockRedis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);

        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.AddMonsterAsync(joinCode, "player-1", "Goblin", isAiControlled: false));

        Assert.True(ex.IsActionRejected);
        Assert.Contains("Only the GM", ex.Message);
    }

    [Fact]
    public async Task AddMonster_RejectsWhenNotInPlanningPhase()
    {
        await using var db = CreateDb();
        const string gmUserId = "gm-1";
        const string joinCode = "MON02";
        var (sessionId, _) = await SetupGmSession(db, joinCode, gmUserId);

        var encounterId = Guid.NewGuid().ToString();
        var resolvingEntry = new ActiveEncounterEntry(encounterId, "resolving", 1,
            DateTimeOffset.UtcNow.AddSeconds(30), new List<CombatantRef>());

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(resolvingEntry);

        var service = new EncounterService(db, mockRedis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);

        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.AddMonsterAsync(joinCode, gmUserId, "Goblin", isAiControlled: false));

        Assert.True(ex.IsActionRejected);
        Assert.Contains("planning phase", ex.Message);
    }

    [Fact]
    public async Task AddMonster_SpawnsAtBottomRowAndUpdatesRedis()
    {
        await using var db = CreateDb();
        const string gmUserId = "gm-1";
        const string joinCode = "MON03";
        var (sessionId, _) = await SetupGmSession(db, joinCode, gmUserId);

        var encounterId = Guid.NewGuid();
        var planningEntry = new ActiveEncounterEntry(encounterId.ToString(), "planning", 1,
            DateTimeOffset.UtcNow.AddSeconds(30), new List<CombatantRef>());

        // Positions at y=19, x=0 and x=1 — monster should spawn at x=2
        var existingCombatantId = Guid.NewGuid().ToString();
        var existingCombatantId2 = Guid.NewGuid().ToString();
        var mapEntry = new MapEntry(20, 20, new Dictionary<string, Position>
        {
            [existingCombatantId] = new Position(0, 19),
            [existingCombatantId2] = new Position(1, 19),
        }, new List<string>());

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(planningEntry);
        mockRedis.Setup(r => r.GetMapAsync(encounterId.ToString())).ReturnsAsync(mapEntry);
        mockRedis.Setup(r => r.SetMapAsync(It.IsAny<string>(), It.IsAny<MapEntry>())).Returns(Task.CompletedTask);
        mockRedis.Setup(r => r.SeedCharacterLiveStateAsync(It.IsAny<string>(), 10, "grunt")).Returns(Task.CompletedTask);
        mockRedis.Setup(r => r.SetActiveEncounterAsync(It.IsAny<string>(), It.IsAny<ActiveEncounterEntry>())).Returns(Task.CompletedTask);

        var service = new EncounterService(db, mockRedis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);

        // Two combatants already in the fight: the new monster goes after them.
        db.EncounterCombatants.AddRange(
            new EncounterCombatant { Id = Guid.Parse(existingCombatantId), EncounterId = encounterId, UserId = gmUserId, SortOrder = 0 },
            new EncounterCombatant { Id = Guid.Parse(existingCombatantId2), EncounterId = encounterId, UserId = gmUserId, SortOrder = 1 });
        await db.SaveChangesAsync();

        var result = await service.AddMonsterAsync(joinCode, gmUserId, "Goblin", isAiControlled: false);

        Assert.Equal(2, (await db.EncounterCombatants.SingleAsync(c => c.Id == Guid.Parse(result.MonsterDto.Id))).SortOrder);
        Assert.Equal(2, result.SpawnPosition.X);
        Assert.Equal(19, result.SpawnPosition.Y);
        Assert.Equal("monster", result.MonsterDto.CombatantType);
        // No profile given: the default enemy profile (grunt, 10 HP).
        Assert.Equal(("grunt", 10, 10), (result.MonsterDto.ProfileId, result.MonsterDto.CurrentHp, result.MonsterDto.MaxHp));
        mockRedis.Verify(r => r.SeedCharacterLiveStateAsync(It.IsAny<string>(), 10, "grunt"), Times.Once());
        mockRedis.Verify(r => r.SetActiveEncounterAsync(It.IsAny<string>(), It.Is<ActiveEncounterEntry>(e =>
            e.Combatants.Any(c => c.CombatantType == "monster"))), Times.Once());
    }

    [Fact]
    public async Task AddMonster_DefaultsBlankNameToMonster()
    {
        await using var db = CreateDb();
        const string gmUserId = "gm-1";
        const string joinCode = "MON04";
        var (sessionId, _) = await SetupGmSession(db, joinCode, gmUserId);

        var encounterId = Guid.NewGuid();
        var planningEntry = new ActiveEncounterEntry(encounterId.ToString(), "planning", 1,
            DateTimeOffset.UtcNow.AddSeconds(30), new List<CombatantRef>());
        var mapEntry = new MapEntry(20, 20, new Dictionary<string, Position>(), new List<string>());

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(planningEntry);
        mockRedis.Setup(r => r.GetMapAsync(encounterId.ToString())).ReturnsAsync(mapEntry);
        mockRedis.Setup(r => r.SetMapAsync(It.IsAny<string>(), It.IsAny<MapEntry>())).Returns(Task.CompletedTask);
        mockRedis.Setup(r => r.SeedCharacterLiveStateAsync(It.IsAny<string>(), 10, "grunt")).Returns(Task.CompletedTask);
        mockRedis.Setup(r => r.SetActiveEncounterAsync(It.IsAny<string>(), It.IsAny<ActiveEncounterEntry>())).Returns(Task.CompletedTask);

        var service = new EncounterService(db, mockRedis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);

        var result = await service.AddMonsterAsync(joinCode, gmUserId, "   ", isAiControlled: false);

        Assert.Equal("Monster", result.MonsterDto.CharacterName);
    }

    [Fact]
    public async Task EndEncounter_MarksEndedLogsEventAndClearsLiveState()
    {
        await using var db = CreateDb();
        var (sessionId, _) = await SetupGmSession(db, "END123", "gm-user");
        var encounterId = Guid.NewGuid();
        db.Encounters.Add(new Encounter
        {
            Id = encounterId,
            GameSessionId = sessionId,
            Status = EncounterStatus.Active,
            RoundNumber = 1,
            StartedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        var mockRedis = new Mock<IRedisGameState>();
        var service = new EncounterService(db, mockRedis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);

        await service.EndEncounterAsync(encounterId, "party", 4);

        var encounter = await db.Encounters.SingleAsync(e => e.Id == encounterId);
        Assert.Equal(EncounterStatus.Ended, encounter.Status);
        Assert.NotNull(encounter.EndedAt);
        Assert.Equal(4, encounter.RoundNumber);

        var evt = await db.GameEvents.SingleAsync(e => e.EncounterId == encounterId);
        Assert.Equal("encounter_ended", evt.EventType);
        Assert.Contains("\"winningSide\":\"party\"", evt.Payload);
        Assert.Contains("\"roundNumber\":4", evt.Payload);

        mockRedis.Verify(r => r.ClearPlannedActionsAsync(encounterId.ToString()), Times.Once);
        mockRedis.Verify(r => r.ClearLockedInAsync(encounterId.ToString()), Times.Once);
        mockRedis.Verify(r => r.DeleteActiveEncounterAsync(sessionId.ToString()), Times.Once);
    }

    [Fact]
    public async Task StartEncounter_CarriesAiFlagFromPendingMonsterToCombatantRedisAndDtos()
    {
        await using var db = CreateDb();
        const string gmUserId = "gm-ai";
        var (sessionId, _) = await SetupGmSession(db, "AIFLAG", gmUserId);
        var character = new Character { Id = Guid.NewGuid(), UserId = "player-1", Name = "Hero", ClassId = "reaver" };
        db.Characters.Add(character);
        await db.SaveChangesAsync();

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetPlayersAsync(sessionId.ToString())).ReturnsAsync(new Dictionary<string, PlayerEntry>
        {
            ["player-1"] = new PlayerEntry("Hero", character.Id.ToString()),
        });
        mockRedis.Setup(r => r.GetPendingMonstersAsync(sessionId.ToString())).ReturnsAsync(
        [
            new PendingMonster("Goblin", IsAiControlled: true),
            new PendingMonster("Puppet", IsAiControlled: false, Profile: "brute"),
        ]);
        ActiveEncounterEntry? stored = null;
        mockRedis.Setup(r => r.SetActiveEncounterAsync(sessionId.ToString(), It.IsAny<ActiveEncounterEntry>()))
            .Callback<string, ActiveEncounterEntry>((_, e) => stored = e)
            .Returns(Task.CompletedTask);

        var service = new EncounterService(db, mockRedis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);
        var result = await service.StartEncounterAsync("AIFLAG", gmUserId);

        var goblin = await db.EncounterCombatants.SingleAsync(c => c.CharacterName == "Goblin");
        var puppet = await db.EncounterCombatants.SingleAsync(c => c.CharacterName == "Puppet");
        Assert.True(goblin.IsAiControlled);
        Assert.False(puppet.IsAiControlled);

        Assert.True(stored!.Combatants.Single(c => c.Id == goblin.Id.ToString()).IsAiControlled);
        Assert.False(stored.Combatants.Single(c => c.Id == puppet.Id.ToString()).IsAiControlled);

        // Created in order: players, then the staged monsters.
        Assert.Equal(["Hero", "Goblin", "Puppet"],
            await db.EncounterCombatants.OrderBy(c => c.SortOrder).Select(c => c.CharacterName).ToListAsync());
        Assert.Equal([0, 1, 2], await db.EncounterCombatants.OrderBy(c => c.SortOrder).Select(c => c.SortOrder).ToListAsync());

        Assert.True(result.Payload.Combatants.Single(c => c.CharacterName == "Goblin").IsAiControlled);
        Assert.True(result.PlanningPayload.Combatants.Single(c => c.CharacterName == "Goblin").IsAiControlled);
        Assert.False(result.PlanningPayload.Combatants.Single(c => c.CharacterName == "Hero").IsAiControlled);
    }

    [Fact]
    public async Task StartEncounter_BuildsCharactersFromTheirClass_AndStartsThemAtTheirSavedHp()
    {
        await using var db = CreateDb();
        const string gmUserId = "gm-prof";
        var (sessionId, _) = await SetupGmSession(db, "PROF01", gmUserId);
        // Reaver 3 with its level-2 choice made (Brace); hurt from the last battle and carrying one injury.
        var hero = new Character
        {
            Id = Guid.NewGuid(), UserId = "p1", Name = "Hero", ClassId = "reaver", Level = 3,
            Choices = new() { [2] = "brace" }, Injuries = 1, CurrentHp = 7,
        };
        var fresh = new Character { Id = Guid.NewGuid(), UserId = "p2", Name = "Fresh", ClassId = "ranger" }; // null HP: full
        db.Characters.AddRange(hero, fresh);
        await db.SaveChangesAsync();

        var seeded = new Dictionary<string, (int Hp, string Profile)>();
        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetPlayersAsync(sessionId.ToString())).ReturnsAsync(new Dictionary<string, PlayerEntry>
        {
            ["p1"] = new PlayerEntry("Hero", hero.Id.ToString()),
            ["p2"] = new PlayerEntry("Fresh", fresh.Id.ToString()),
        });
        mockRedis.Setup(r => r.GetPendingMonstersAsync(sessionId.ToString())).ReturnsAsync(
        [
            new PendingMonster("Ogre", IsAiControlled: true, Profile: "brute"),
            new PendingMonster("Old Goblin", IsAiControlled: false), // staged before 3B.1: default enemy profile
        ]);
        mockRedis.Setup(r => r.SeedCharacterLiveStateAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>()))
            .Callback<string, int, string>((key, hp, profile) => seeded[key] = (hp, profile))
            .Returns(Task.CompletedTask);

        var service = new EncounterService(db, mockRedis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);
        var result = await service.StartEncounterAsync("PROF01", gmUserId);

        var expectedHero = CharacterBuild.Build(
            BuildInput.Of("reaver", 3, new Dictionary<int, string> { [2] = "brace" }, injuries: 1), TestProfiles.Catalog.Classes);
        var expectedFresh = CharacterBuild.Build(BuildInput.Of("ranger", 1), TestProfiles.Catalog.Classes);
        var rows = await db.EncounterCombatants.ToDictionaryAsync(c => c.CharacterName);
        Assert.Equal(("reaver", "Reaver 3", expectedHero.MaxHp), (rows["Hero"].Profile!.ProfileId, rows["Hero"].Profile!.ProfileName, rows["Hero"].Profile!.MaxHp));
        Assert.Contains(rows["Hero"].Profile!.Abilities!, a => a.Id == "brace");
        Assert.Equal("ranger", rows["Fresh"].Profile!.ProfileId);
        Assert.Equal("brute", rows["Ogre"].Profile!.ProfileId);
        Assert.Equal("grunt", rows["Old Goblin"].Profile!.ProfileId);

        Assert.Equal((7, "reaver"), seeded[hero.Id.ToString()]); // players keyed by character ID, at their saved HP
        Assert.Equal((expectedFresh.MaxHp, "ranger"), seeded[fresh.Id.ToString()]);
        Assert.Equal((28, "brute"), seeded[rows["Ogre"].Id.ToString()]);

        var heroDto = result.Payload.Combatants.Single(c => c.CharacterName == "Hero");
        Assert.Equal((7, expectedHero.MaxHp, "Reaver 3"), (heroDto.CurrentHp, heroDto.MaxHp, heroDto.ProfileName));
        Assert.Equal(7, result.PlanningPayload.Combatants.Single(c => c.CharacterName == "Hero").CurrentHp);
    }

    [Theory]
    [InlineData(500, 24)] // above the built max (Vanguard 1: 24): capped
    [InlineData(0, 1)]    // at least 1: they come back up with 1 (CP14)
    [InlineData(-3, 1)]
    public async Task StartEncounter_SavedHpIsCappedAtTheBuiltMax_AndIsAtLeastOne(int saved, int expected)
    {
        await using var db = CreateDb();
        var (sessionId, _) = await SetupGmSession(db, "HPCAP1", "gm");
        var hero = new Character { Id = Guid.NewGuid(), UserId = "p1", Name = "Hero", ClassId = "vanguard", CurrentHp = saved };
        db.Characters.Add(hero);
        await db.SaveChangesAsync();
        var seeded = new Dictionary<string, int>();
        var redis = new Mock<IRedisGameState>();
        redis.Setup(r => r.GetPlayersAsync(sessionId.ToString())).ReturnsAsync(new Dictionary<string, PlayerEntry>
        {
            ["p1"] = new PlayerEntry("Hero", hero.Id.ToString()),
        });
        redis.Setup(r => r.GetPendingMonstersAsync(sessionId.ToString())).ReturnsAsync([]);
        redis.Setup(r => r.SeedCharacterLiveStateAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>()))
            .Callback<string, int, string>((key, hp, _) => seeded[key] = hp).Returns(Task.CompletedTask);

        await new EncounterService(db, redis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance)
            .StartEncounterAsync("HPCAP1", "gm");

        Assert.Equal(expected, seeded[hero.Id.ToString()]);
    }

    [Fact]
    public async Task StartEncounter_RefusesACharacterStillInAnotherActiveEncounter()
    {
        await using var db = CreateDb();
        var (sessionId, _) = await SetupGmSession(db, "BUSY01", "gm");
        var hero = new Character { Id = Guid.NewGuid(), UserId = "p1", Name = "Mira", ClassId = "ranger" };
        db.Characters.Add(hero);
        db.Encounters.Add(new Encounter
        {
            Id = Guid.NewGuid(), GameSessionId = Guid.NewGuid(), Status = EncounterStatus.Active, StartedAt = DateTimeOffset.UtcNow,
            Combatants = [new EncounterCombatant { Id = Guid.NewGuid(), UserId = "p1", CharacterId = hero.Id, CharacterName = "Mira", CombatantType = "player" }],
        });
        await db.SaveChangesAsync();
        var redis = new Mock<IRedisGameState>();
        redis.Setup(r => r.GetPlayersAsync(sessionId.ToString())).ReturnsAsync(new Dictionary<string, PlayerEntry>
        {
            ["p1"] = new PlayerEntry("Mira", hero.Id.ToString()),
        });

        var ex = await Assert.ThrowsAsync<GameActionException>(() =>
            new EncounterService(db, redis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance)
                .StartEncounterAsync("BUSY01", "gm"));
        Assert.Equal("Mira is still in a battle in another session.", ex.Message);
        Assert.Equal(1, await db.Encounters.CountAsync()); // nothing started
    }

    [Fact]
    public async Task StartEncounter_ACharacterThatCantBeBuilt_FailsNamingIt()
    {
        await using var db = CreateDb();
        var (sessionId, _) = await SetupGmSession(db, "BROKEN", "gm");
        var hero = new Character
        {
            Id = Guid.NewGuid(), UserId = "p1", Name = "Odd", ClassId = "ranger", Level = 2, Choices = new() { [2] = "not_an_option" },
        };
        db.Characters.Add(hero);
        await db.SaveChangesAsync();
        var redis = new Mock<IRedisGameState>();
        redis.Setup(r => r.GetPlayersAsync(sessionId.ToString())).ReturnsAsync(new Dictionary<string, PlayerEntry>
        {
            ["p1"] = new PlayerEntry("Odd", hero.Id.ToString()),
        });

        var ex = await Assert.ThrowsAsync<GameActionException>(() =>
            new EncounterService(db, redis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance)
                .StartEncounterAsync("BROKEN", "gm"));
        Assert.StartsWith("Odd can't fight: Ranger 2: level 2 doesn't offer 'not_an_option'", ex.Message);
    }

    // ----- Abandoning (SPRINT_H2_1 P5) -----

    [Fact]
    public async Task AbandonEncounter_EndsItAsAbandoned_WritesNothingBack_AndClearsRedis()
    {
        await using var db = CreateDb();
        var (sessionId, _) = await SetupGmSession(db, "ABAND1", "gm");
        var hero = new Character { Id = Guid.NewGuid(), UserId = "p1", Name = "Mira", ClassId = "ranger", CurrentHp = 9, Injuries = 1 };
        db.Characters.Add(hero);
        var encounterId = Guid.NewGuid();
        db.Encounters.Add(new Encounter
        {
            Id = encounterId, GameSessionId = sessionId, Status = EncounterStatus.Active, StartedAt = DateTimeOffset.UtcNow, RoundNumber = 4,
            Combatants = [new EncounterCombatant { Id = Guid.NewGuid(), UserId = "p1", CharacterId = hero.Id, CharacterName = "Mira", CombatantType = "player" }],
        });
        await db.SaveChangesAsync();
        var redis = new Mock<IRedisGameState>();

        var result = await new EncounterService(db, redis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance)
            .AbandonEncounterAsync("ABAND1", "gm");

        Assert.Equal((sessionId, encounterId, 4), (result.SessionId, result.EncounterId, result.FinalRoundNumber));
        var encounter = await db.Encounters.SingleAsync();
        Assert.Equal(EncounterStatus.Ended, encounter.Status);
        Assert.NotNull(encounter.EndedAt);
        var ended = await db.GameEvents.SingleAsync(e => e.EventType == "encounter_ended");
        Assert.Contains("\"winningSide\":\"abandoned\"", ended.Payload);
        var after = await db.Characters.SingleAsync();
        Assert.Equal((9, 1), (after.CurrentHp, after.Injuries)); // the battle didn't count
        redis.Verify(r => r.DeleteActiveEncounterAsync(sessionId.ToString()), Times.Once);
        redis.Verify(r => r.ClearPlannedActionsAsync(encounterId.ToString()), Times.Once);
    }

    [Fact]
    public async Task AbandonEncounter_GmOnly_AndNeedsAnActiveEncounter()
    {
        await using var db = CreateDb();
        var (_, campaignId) = await SetupGmSession(db, "ABAND2", "gm");
        db.CampaignMembers.Add(new CampaignMember { Id = Guid.NewGuid(), CampaignId = campaignId, UserId = "p1", Role = CampaignRole.Player });
        await db.SaveChangesAsync();
        var service = new EncounterService(db, new Mock<IRedisGameState>().Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);

        var notGm = await Assert.ThrowsAsync<GameActionException>(() => service.AbandonEncounterAsync("ABAND2", "p1"));
        Assert.Equal("Only the GM can end the encounter.", notGm.Message);
        var none = await Assert.ThrowsAsync<GameActionException>(() => service.AbandonEncounterAsync("ABAND2", "gm"));
        Assert.Equal("There's no battle to end.", none.Message);
        Assert.True(none.IsActionRejected);
    }

    [Fact]
    public async Task EndEncounter_AfterAnAbandon_DoesNothing()
    {
        await using var db = CreateDb();
        var (sessionId, _) = await SetupGmSession(db, "ABAND3", "gm");
        var encounterId = Guid.NewGuid();
        db.Encounters.Add(new Encounter
        {
            Id = encounterId, GameSessionId = sessionId, Status = EncounterStatus.Ended, StartedAt = DateTimeOffset.UtcNow, RoundNumber = 2,
        });
        await db.SaveChangesAsync();
        var redis = new Mock<IRedisGameState>();

        var results = await new EncounterService(db, redis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance)
            .EndEncounterAsync(encounterId, "party", 2);

        Assert.Null(results);
        Assert.Empty(db.GameEvents);
        redis.Verify(r => r.DeleteActiveEncounterAsync(It.IsAny<string>()), Times.Never);
    }

    // ----- Results written back (SPRINT_H2_1 R1–R3) -----

    /// <summary>An active encounter with one combatant per character, in this order, and the Redis that ends it.</summary>
    private static async Task<(Guid EncounterId, Mock<IRedisGameState> Redis)> Fighting(
        AppDbContext db, params (Character Character, int Hp, string? Status)[] party)
    {
        var (sessionId, _) = await SetupGmSession(db, "RES" + Random.Shared.Next(100, 999), "gm");
        var encounterId = Guid.NewGuid();
        var redis = new Mock<IRedisGameState>();
        var combatants = new List<EncounterCombatant>();
        for (int i = 0; i < party.Length; i++)
        {
            var (character, hp, status) = party[i];
            db.Characters.Add(character);
            var c = new EncounterCombatant
            {
                Id = Guid.NewGuid(), UserId = character.UserId, CharacterId = character.Id, CharacterName = character.Name,
                CombatantType = "player", SortOrder = i,
            };
            combatants.Add(c);
            redis.Setup(r => r.GetCharacterHpAsync(character.Id.ToString())).ReturnsAsync(hp);
            if (status is not null)
            {
                redis.Setup(r => r.IsDefeatedAsync(encounterId.ToString(), c.Id.ToString())).ReturnsAsync(true);
                redis.Setup(r => r.GetStatusAsync(encounterId.ToString(), c.Id.ToString()))
                    .ReturnsAsync(new CombatantStatusEntry(status, status == "downed" ? 1 : 0));
            }
        }
        // A monster: never written anywhere.
        combatants.Add(new EncounterCombatant { Id = Guid.NewGuid(), UserId = "gm", CharacterName = "Goblin", CombatantType = "monster", SortOrder = 9 });
        db.Encounters.Add(new Encounter
        {
            Id = encounterId, GameSessionId = sessionId, Status = EncounterStatus.Active, StartedAt = DateTimeOffset.UtcNow,
            RoundNumber = 3, Combatants = combatants,
        });
        await db.SaveChangesAsync();
        return (encounterId, redis);
    }

    private static int MaxHp(string classId, int injuries = 0) =>
        CharacterBuild.Build(BuildInput.Of(classId, 1, injuries: injuries), TestProfiles.Catalog.Classes).MaxHp;

    [Fact]
    public async Task EndEncounter_WritesEachCharactersHpBack_FromTheRoundsFinalState()
    {
        await using var db = CreateDb();
        var mira = new Character { Id = Guid.NewGuid(), UserId = "p1", Name = "Mira", ClassId = "ranger" }; // full HP
        var (encounterId, redis) = await Fighting(db, (mira, 5, null));

        var results = await new EncounterService(db, redis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance)
            .EndEncounterAsync(encounterId, "party", 3);

        var max = MaxHp("ranger");
        var result = Assert.Single(results!);
        Assert.Equal(new CharacterResultDto(mira.Id.ToString(), "Mira", max, 5, max, 0, 0), result);
        var saved = await db.Characters.SingleAsync();
        Assert.Equal((5, 0), (saved.CurrentHp, saved.Injuries));

        var evt = await db.GameEvents.SingleAsync(e => e.EventType == "character_result");
        Assert.Contains($"\"hpBefore\":{max}", evt.Payload);
        Assert.Contains("\"hpAfter\":5", evt.Payload);
        Assert.Contains("\"injuriesAfter\":0", evt.Payload);
        Assert.Contains("\"status\":\"standing\"", evt.Payload);
        Assert.Single(db.GameEvents, e => e.EventType == "encounter_ended");
    }

    [Theory]
    [InlineData("downed")]
    [InlineData("stable")]
    [InlineData("dead")]
    public async Task EndEncounter_ACharacterThatFell_GainsAnInjury_AndComesBackWithOneHp(string status)
    {
        await using var db = CreateDb();
        var bram = new Character { Id = Guid.NewGuid(), UserId = "p1", Name = "Bram", ClassId = "vanguard", CurrentHp = 10 };
        var (encounterId, redis) = await Fighting(db, (bram, 0, status));

        var results = await new EncounterService(db, redis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance)
            .EndEncounterAsync(encounterId, "enemy", 3);

        var result = Assert.Single(results!);
        var injuredMax = MaxHp("vanguard", injuries: 1);
        Assert.Equal((10, 1, injuredMax, 1, MaxHp("vanguard") - injuredMax), (result.HpBefore, result.HpAfter, result.MaxHp, result.InjuriesGained, result.MaxHpLost));
        var saved = await db.Characters.SingleAsync();
        Assert.Equal((1, 1), (saved.CurrentHp, saved.Injuries));
        Assert.Contains($"\"status\":\"{status}\"", (await db.GameEvents.SingleAsync(e => e.EventType == "character_result")).Payload);
    }

    [Fact]
    public async Task EndEncounter_Retreat_TheEscapedKeepTheirHp_TheOthersAreLeftBehind()
    {
        // SPRINT_H2_2 E7
        await using var db = CreateDb();
        var mira = new Character { Id = Guid.NewGuid(), UserId = "p1", Name = "Mira", ClassId = "ranger" };
        var bram = new Character { Id = Guid.NewGuid(), UserId = "p2", Name = "Bram", ClassId = "vanguard" };
        var worn = new Character { Id = Guid.NewGuid(), UserId = "p3", Name = "Worn", ClassId = "vanguard", Injuries = 2 };
        var (encounterId, redis) = await Fighting(db, (mira, 5, "escaped"), (bram, 0, "downed"), (worn, 0, "dead"));

        var results = (await new EncounterService(db, redis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance)
            .EndEncounterAsync(encounterId, "retreat", 3))!.ToDictionary(r => r.Name);

        Assert.Equal((5, 0, false), (results["Mira"].HpAfter, results["Mira"].InjuriesGained, results["Mira"].LeftBehind));
        Assert.Equal((1, 2, true), (results["Bram"].HpAfter, results["Bram"].InjuriesGained, results["Bram"].LeftBehind));
        Assert.Equal(MaxHp("vanguard") - MaxHp("vanguard", injuries: 2), results["Bram"].MaxHpLost);
        Assert.Equal((1, true), (results["Worn"].InjuriesGained, results["Worn"].LeftBehind)); // three at most
        var payloads = await db.GameEvents.Where(e => e.EventType == "character_result").Select(e => e.Payload).ToListAsync();
        Assert.Equal(2, payloads.Count(p => p.Contains("\"status\":\"left_behind\"")));
        Assert.Single(payloads, p => p.Contains("\"status\":\"escaped\""));
    }

    [Fact]
    public async Task EndEncounter_AfterADefeatOrVictory_AnEscapedCharacterIsUnhurt()
    {
        await using var db = CreateDb();
        var mira = new Character { Id = Guid.NewGuid(), UserId = "p1", Name = "Mira", ClassId = "ranger" };
        var (encounterId, redis) = await Fighting(db, (mira, 5, "escaped"));
        var result = Assert.Single((await new EncounterService(db, redis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance)
            .EndEncounterAsync(encounterId, "party", 3))!);
        Assert.Equal((5, 0, false), (result.HpAfter, result.InjuriesGained, result.LeftBehind));
    }

    [Fact]
    public async Task EndEncounter_InjuriesStopAtThree_AndHpIsCappedAtTheNewMax()
    {
        await using var db = CreateDb();
        var worn = new Character { Id = Guid.NewGuid(), UserId = "p1", Name = "Worn", ClassId = "vanguard", Injuries = 3, CurrentHp = 2 };
        // Stable with HP to spare (a heal that didn't land in time is impossible, but the cap must hold anyway).
        var (encounterId, redis) = await Fighting(db, (worn, 500, "stable"));

        var result = Assert.Single((await new EncounterService(db, redis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance)
            .EndEncounterAsync(encounterId, "party", 3))!);

        Assert.Equal((0, MaxHp("vanguard", injuries: 3), 0), (result.InjuriesGained, result.HpAfter, result.MaxHpLost));
        Assert.Equal(3, (await db.Characters.SingleAsync()).Injuries);
    }

    [Fact]
    public async Task EndEncounter_Twice_WritesBackOnce()
    {
        await using var db = CreateDb();
        var mira = new Character { Id = Guid.NewGuid(), UserId = "p1", Name = "Mira", ClassId = "ranger" };
        var (encounterId, redis) = await Fighting(db, (mira, 0, "downed"));
        var service = new EncounterService(db, redis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);

        Assert.NotNull(await service.EndEncounterAsync(encounterId, "enemy", 3));
        Assert.Null(await service.EndEncounterAsync(encounterId, "enemy", 3));

        Assert.Equal(1, (await db.Characters.SingleAsync()).Injuries);
        Assert.Single(db.GameEvents, e => e.EventType == "character_result");
        redis.Verify(r => r.DeleteActiveEncounterAsync(It.IsAny<string>()), Times.Once);
        redis.Verify(r => r.ClearClaimedRoundsAsync(encounterId.ToString()), Times.Once);
    }

    // ----- Maps (3M.2, SPRINT_3M M7) -----

    private static MapCatalog Yard()
    {
        var dir = Directory.CreateTempSubdirectory("maps-").FullName;
        File.WriteAllText(Path.Combine(dir, "yard.json"), """
            { "id": "yard", "name": "Yard", "terrain": ["......", "..##..", "......", "......", "......", "......"],
              "spawns": { "party": [[1, 5]], "enemy": [[4, 0], [5, 0]] } }
            """);
        return new MapCatalog(dir);
    }

    private static async Task<(EncounterStartedResult Result, MapEntry Map, AppDbContext Db)> StartOnMap(string? mapId, int players, int monsters)
    {
        var db = CreateDb();
        var (sessionId, _) = await SetupGmSession(db, "MAP01", "gm");
        var entries = new Dictionary<string, PlayerEntry>();
        for (int i = 0; i < players; i++)
        {
            var c = new Character { Id = Guid.NewGuid(), UserId = $"p{i}", Name = $"Hero {i}", ClassId = "reaver" };
            db.Characters.Add(c);
            entries[$"p{i}"] = new PlayerEntry(c.Name, c.Id.ToString());
        }
        await db.SaveChangesAsync();

        MapEntry? stored = null;
        var redis = new Mock<IRedisGameState>();
        redis.Setup(r => r.GetPlayersAsync(sessionId.ToString())).ReturnsAsync(entries);
        redis.Setup(r => r.GetPendingMonstersAsync(sessionId.ToString()))
            .ReturnsAsync(Enumerable.Range(0, monsters).Select(i => new PendingMonster($"Goblin {i}", true)).ToList());
        redis.Setup(r => r.SetMapAsync(It.IsAny<string>(), It.IsAny<MapEntry>()))
            .Callback<string, MapEntry>((_, m) => stored = m).Returns(Task.CompletedTask);

        var service = new EncounterService(db, redis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance, Yard());
        var result = await service.StartEncounterAsync("MAP01", "gm", mapId);
        return (result, stored!, db);
    }

    [Fact]
    public async Task StartEncounter_OnAMap_UsesItsSpawnsAndSnapshotsIt()
    {
        var (result, map, db) = await StartOnMap("yard", players: 1, monsters: 2);
        await using var _ = db;

        Assert.Equal(("yard", 6, 6), (map.MapId, map.GridWidth, map.GridHeight));
        Assert.Equal("..##..", map.Terrain![1]);
        Assert.Equal("yard", (await db.Encounters.SingleAsync()).MapId);
        var rows = await db.EncounterCombatants.ToDictionaryAsync(c => c.Id.ToString(), c => c.CharacterName);
        var at = map.Positions.ToDictionary(kv => rows[kv.Key], kv => (kv.Value.X, kv.Value.Y));
        Assert.Equal((1, 5), at["Hero 0"]);
        Assert.Equal((4, 0), at["Goblin 0"]);
        Assert.Equal((5, 0), at["Goblin 1"]);
        Assert.Equal(("yard", "Yard"), (result.Payload.Map.MapId, result.Payload.Map.MapName));
    }

    [Fact]
    public async Task StartEncounter_MoreCombatantsThanSpawns_GoOnTheNearestFreeFloorCells()
    {
        var (_, map, db) = await StartOnMap("yard", players: 3, monsters: 3);
        await using var _d = db;

        var rows = await db.EncounterCombatants.ToDictionaryAsync(c => c.Id.ToString(), c => c.CharacterName);
        var at = map.Positions.ToDictionary(kv => rows[kv.Key], kv => (kv.Value.X, kv.Value.Y));
        // Players: the one spawn (1,5), then the nearest free cells to it: (0,4), (1,4) (distance 1, top to bottom, left to right).
        Assert.Equal([(1, 5), (0, 4), (1, 4)], new[] { at["Hero 0"], at["Hero 1"], at["Hero 2"] });
        // Monsters: (4,0), (5,0), then next to (5,0): (4,1) (row 0 before row 1; (2,1)/(3,1) are walls anyway).
        Assert.Equal([(4, 0), (5, 0), (4, 1)], new[] { at["Goblin 0"], at["Goblin 1"], at["Goblin 2"] });
        Assert.Equal(6, map.Positions.Values.Distinct().Count());
    }

    [Fact]
    public async Task StartEncounter_NoMap_IsTheBlank20By20Grid()
    {
        var (result, map, db) = await StartOnMap(null, players: 2, monsters: 2);
        await using var _ = db;

        Assert.Equal((null, null, 20, 20), (map.MapId, map.Terrain, map.GridWidth, map.GridHeight));
        var cells = map.Positions.Values.Select(p => (p.X, p.Y)).OrderBy(p => p.Y).ThenBy(p => p.X).ToList();
        Assert.Equal([(0, 0), (1, 0), (0, 19), (1, 19)], cells);
        Assert.Null(result.Payload.Map.MapId);
    }

    [Fact]
    public async Task StartEncounter_UnknownMap_IsRejected()
    {
        var ex = await Assert.ThrowsAsync<GameActionException>(() => StartOnMap("nowhere", 1, 1));
        Assert.True(ex.IsActionRejected);
        Assert.Contains("nowhere", ex.Message);
    }

    [Fact]
    public async Task AddMonster_WithProfile_SpawnsWithThatProfile()
    {
        await using var db = CreateDb();
        var (sessionId, _) = await SetupGmSession(db, "MON05", "gm-1");
        var encounterId = Guid.NewGuid();
        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(
            new ActiveEncounterEntry(encounterId.ToString(), "planning", 1, DateTimeOffset.UtcNow, []));
        mockRedis.Setup(r => r.GetMapAsync(encounterId.ToString())).ReturnsAsync(new MapEntry(20, 20, [], []));

        var service = new EncounterService(db, mockRedis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);
        var result = await service.AddMonsterAsync("MON05", "gm-1", "Ogre", isAiControlled: true, profileId: "brute");

        var row = await db.EncounterCombatants.SingleAsync();
        Assert.Equal(("brute", 28, "d10"), (row.Profile!.ProfileId, row.Profile.MaxHp, row.Profile.BaseDamage));
        Assert.Equal((28, 28, "Brute", 4), (result.MonsterDto.CurrentHp, result.MonsterDto.MaxHp, result.MonsterDto.ProfileName, result.MonsterDto.MovementRange));
        mockRedis.Verify(r => r.SeedCharacterLiveStateAsync(row.Id.ToString(), 28, "brute"), Times.Once());
    }

    [Fact]
    public async Task AddMonster_UnknownProfile_IsRejected()
    {
        await using var db = CreateDb();
        await SetupGmSession(db, "MON06", "gm-1");
        var service = new EncounterService(db, new Mock<IRedisGameState>().Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);

        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.AddMonsterAsync("MON06", "gm-1", "Dragon", isAiControlled: false, profileId: "dragon"));

        Assert.True(ex.IsActionRejected);
        Assert.Contains("dragon", ex.Message);
    }

    [Fact]
    public async Task AddMonster_BeforeTheEncounter_StagesTheProfile()
    {
        await using var db = CreateDb();
        var (sessionId, _) = await SetupGmSession(db, "MON07", "gm-1");
        var mockRedis = new Mock<IRedisGameState>();

        var service = new EncounterService(db, mockRedis.Object, TestProfiles.Catalog, NullLogger<EncounterService>.Instance);
        var result = await service.AddMonsterAsync("MON07", "gm-1", "Ogre", isAiControlled: false, profileId: "brute");

        mockRedis.Verify(r => r.AddPendingMonsterAsync(sessionId.ToString(), new PendingMonster("Ogre", false, "brute")), Times.Once());
        Assert.Equal((28, "Brute"), (result.MonsterDto.MaxHp, result.MonsterDto.ProfileName));
    }

    [Theory]
    [InlineData("{\"name\":\"Goblin\",\"isAiControlled\":true,\"profile\":\"brute\"}", "Goblin", true, "brute")]
    [InlineData("{\"name\":\"Goblin\",\"isAiControlled\":true}", "Goblin", true, null)] // before 3B.1 profiles
    [InlineData("Old Goblin", "Old Goblin", false, null)]       // entries written before the AI flag existed
    [InlineData("{not json", "{not json", false, null)]
    public void PendingMonster_ParsesJsonAndPlainNames(string stored, string name, bool ai, string? profile) =>
        Assert.Equal(new PendingMonster(name, ai, profile), RedisGameState.ParsePendingMonster(stored));
}
