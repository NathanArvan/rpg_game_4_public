using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Models;
using RpgGame.Api.Services;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;

namespace RpgGame.Api.Tests;

public class PlanningServiceTests
{
    private static AppDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

    private static ActiveEncounterEntry MakeActiveEncounter(string encounterId, string userId, string combatantId) =>
        new(encounterId, "planning", 1, DateTimeOffset.UtcNow.AddSeconds(30),
            new List<CombatantRef> { new(combatantId, userId) });

    private static ActiveEncounterEntry MakeActiveEncounterWithMonster(
        string encounterId, string gmUserId, string monsterId, string? playerId = null, string? playerCombatantId = null)
    {
        var combatants = new List<CombatantRef> { new(monsterId, gmUserId, "monster") };
        if (playerId is not null && playerCombatantId is not null)
            combatants.Add(new CombatantRef(playerCombatantId, playerId, "player"));
        return new(encounterId, "planning", 1, DateTimeOffset.UtcNow.AddSeconds(30), combatants);
    }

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
    public async Task PlanAction_RejectsMoveOutOfRange()
    {
        await using var db = CreateDb();
        var sessionId = Guid.NewGuid();
        var encounterId = Guid.NewGuid();
        const string userId = "user-1";
        const string joinCode = "PLAN01";
        var combatantId = Guid.NewGuid().ToString();

        db.GameSessions.Add(new GameSession
        {
            Id = sessionId,
            CampaignId = Guid.NewGuid(),
            JoinCode = joinCode,
            StartedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        var activeEntry = MakeActiveEncounter(encounterId.ToString(), userId, combatantId);
        var mapEntry = new MapEntry(
            20, 20,
            new Dictionary<string, Position> { [combatantId] = new Position(0, 0) },
            new List<string>());

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(activeEntry);
        mockRedis.Setup(r => r.IsDefeatedAsync(encounterId.ToString(), combatantId)).ReturnsAsync(false);
        mockRedis.Setup(r => r.GetMapAsync(encounterId.ToString())).ReturnsAsync(mapEntry);

        var service = new PlanningService(db, mockRedis.Object, NullLogger<PlanningService>.Instance);

        var action = new PlannedActionArray(new List<PlannedActionEntry>
        {
            new("move", new PositionDto(0, 7), null),
        });

        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.PlanActionAsync(joinCode, userId, action));

        Assert.True(ex.IsActionRejected);
        Assert.Contains("movement; you have", ex.Message);
    }

    /// <summary>One player combatant whose stored profile has the given movement range, standing at (0, 0).</summary>
    private static async Task<(PlanningService Service, Mock<IRedisGameState> Redis, string JoinCode, string CombatantId)> SetupMover(
        AppDbContext db, int movementRange, int? maxAp = null)
    {
        var sessionId = Guid.NewGuid();
        var encounterId = Guid.NewGuid();
        var combatantId = Guid.NewGuid();
        const string joinCode = "MOVE01";
        db.GameSessions.Add(new GameSession { Id = sessionId, CampaignId = Guid.NewGuid(), JoinCode = joinCode, StartedAt = DateTimeOffset.UtcNow });
        db.EncounterCombatants.Add(new EncounterCombatant
        {
            Id = combatantId, EncounterId = encounterId, UserId = "user-1", CharacterName = "Mover",
            CombatantType = "player", Profile = TestProfiles.Values(move: movementRange, ap: maxAp),
        });
        await db.SaveChangesAsync();

        var id = combatantId.ToString();
        var redis = new Mock<IRedisGameState>();
        redis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(MakeActiveEncounter(encounterId.ToString(), "user-1", id));
        redis.Setup(r => r.GetMapAsync(encounterId.ToString())).ReturnsAsync(
            new MapEntry(20, 20, new Dictionary<string, Position> { [id] = new Position(0, 0) }, []));
        return (new PlanningService(db, redis.Object, NullLogger<PlanningService>.Instance), redis, joinCode, id);
    }

    private static PlannedActionArray MoveTo(int x, int y) => new([new("move", new PositionDto(x, y), null)]);

    private static PlannedActionEntry MoveEntry(int x, int y) => new("move", new PositionDto(x, y), null);
    private static readonly PlannedActionEntry DefendEntry = new("defend", null, null);

    // ----- Action queues (3B.2) -----

    [Fact]
    public async Task PlanAction_AcceptsAQueueThatFitsTheApBudget()
    {
        await using var db = CreateDb();
        var (service, redis, joinCode, id) = await SetupMover(db, 6, maxAp: 4);
        string? stored = null;
        redis.Setup(r => r.SetPlannedActionAsync(It.IsAny<string>(), id, It.IsAny<string>()))
            .Callback<string, string, string>((_, _, json) => stored = json)
            .Returns(Task.CompletedTask);

        var queue = new PlannedActionArray([MoveEntry(2, 0), MoveEntry(2, 2), DefendEntry, DefendEntry]);
        Assert.True((await service.PlanActionAsync(joinCode, "user-1", queue)).Success);
        Assert.Contains("\"actions\":[", stored);
        Assert.Equal(4, System.Text.Json.JsonDocument.Parse(stored!).RootElement.GetProperty("actions").GetArrayLength());
    }

    [Fact]
    public async Task PlanAction_RejectsAQueueOverTheApBudget()
    {
        await using var db = CreateDb();
        var (service, redis, joinCode, _) = await SetupMover(db, 6, maxAp: 3);

        var queue = new PlannedActionArray([MoveEntry(1, 0), DefendEntry, DefendEntry, DefendEntry]);
        var ex = await Assert.ThrowsAsync<GameActionException>(() => service.PlanActionAsync(joinCode, "user-1", queue));
        Assert.True(ex.IsActionRejected);
        Assert.Contains("Not enough AP", ex.Message);
        redis.Verify(r => r.SetPlannedActionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task PlanAction_Disengage_IsAMoveThatCostsTwoAp()
    {
        // 3B.6: Disengage + melee fits 4 AP; it shares the movement range with moves; it needs a cell.
        await using var db = CreateDb();
        var (service, _, joinCode, _) = await SetupMover(db, 6, maxAp: 4);
        var disengage = new PlannedActionEntry("disengage", new PositionDto(2, 0), null);
        Assert.True((await service.PlanActionAsync(joinCode, "user-1",
            new PlannedActionArray([disengage, DefendEntry, DefendEntry]))).Success);

        var over = new PlannedActionArray([disengage, disengage with { TargetCell = new PositionDto(4, 0) }, DefendEntry]);
        Assert.Contains("Not enough AP",
            (await Assert.ThrowsAsync<GameActionException>(() => service.PlanActionAsync(joinCode, "user-1", over))).Message);

        var noCell = new PlannedActionArray([new PlannedActionEntry("disengage", null, null)]);
        Assert.Equal("Move action requires a target cell.",
            (await Assert.ThrowsAsync<GameActionException>(() => service.PlanActionAsync(joinCode, "user-1", noCell))).Message);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(5, false)]
    public async Task PlanAction_ChainedMoves_ShareTheMovementRange(int range, bool accepted)
    {
        // (0,0) → (3,0) → (3,3) walks 6 cells, although (3,3) is only 3 from the start.
        await using var db = CreateDb();
        var (service, _, joinCode, _) = await SetupMover(db, range);
        var queue = new PlannedActionArray([MoveEntry(3, 0), MoveEntry(3, 3)]);

        if (accepted)
            Assert.True((await service.PlanActionAsync(joinCode, "user-1", queue)).Success);
        else
            Assert.Contains($"costs 3 movement; you have {range - 3} left",
                (await Assert.ThrowsAsync<GameActionException>(() => service.PlanActionAsync(joinCode, "user-1", queue))).Message);
    }

    [Fact]
    public async Task PlanAction_EmptyQueue_ClearsThePlan()
    {
        await using var db = CreateDb();
        var (service, redis, joinCode, id) = await SetupMover(db, 6);

        Assert.True((await service.PlanActionAsync(joinCode, "user-1", new PlannedActionArray([]))).Success);
        redis.Verify(r => r.ClearPlannedActionAsync(It.IsAny<string>(), id), Times.Once);
        redis.Verify(r => r.SetPlannedActionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task PlanAction_ProfileWithoutMaxAp_UsesTheDefaultBudget()
    {
        // Profiles stored before 3B.2 have no MaxAp: 4 AP.
        await using var db = CreateDb();
        var (service, _, joinCode, _) = await SetupMover(db, 6, maxAp: null);

        Assert.True((await service.PlanActionAsync(joinCode, "user-1",
            new PlannedActionArray([DefendEntry, DefendEntry, DefendEntry, DefendEntry]))).Success);
        await Assert.ThrowsAsync<GameActionException>(() => service.PlanActionAsync(joinCode, "user-1",
            new PlannedActionArray([DefendEntry, DefendEntry, DefendEntry, DefendEntry, DefendEntry])));
    }

    [Theory]
    [InlineData(4, 4, true)]
    [InlineData(4, 5, false)]
    [InlineData(8, 8, true)]
    [InlineData(8, 9, false)]
    public async Task PlanAction_MoveRangeComesFromTheCombatantsProfile(int range, int distance, bool accepted)
    {
        await using var db = CreateDb();
        var (service, _, joinCode, _) = await SetupMover(db, range);

        if (accepted)
        {
            Assert.True((await service.PlanActionAsync(joinCode, "user-1", MoveTo(distance, 0))).Success);
        }
        else
        {
            var ex = await Assert.ThrowsAsync<GameActionException>(() => service.PlanActionAsync(joinCode, "user-1", MoveTo(distance, 0)));
            Assert.True(ex.IsActionRejected);
            Assert.Contains($"costs {distance} movement; you have {range} left", ex.Message);
        }
    }

    [Fact]
    public async Task PlanAction_RejectsMoveOutsideTheMapsGrid()
    {
        await using var db = CreateDb();
        var (service, redis, joinCode, id) = await SetupMover(db, 6);
        redis.Setup(r => r.GetMapAsync(It.IsAny<string>())).ReturnsAsync(
            new MapEntry(4, 4, new Dictionary<string, Position> { [id] = new Position(0, 0) }, []));

        var ex = await Assert.ThrowsAsync<GameActionException>(() => service.PlanActionAsync(joinCode, "user-1", MoveTo(4, 0)));
        Assert.Contains("out of bounds", ex.Message);
    }

    [Fact]
    public async Task PlanAction_AcceptsMoveWithinRange()
    {
        await using var db = CreateDb();
        var sessionId = Guid.NewGuid();
        var encounterId = Guid.NewGuid();
        const string userId = "user-1";
        const string joinCode = "PLAN02";
        var combatantId = Guid.NewGuid().ToString();

        db.GameSessions.Add(new GameSession
        {
            Id = sessionId,
            CampaignId = Guid.NewGuid(),
            JoinCode = joinCode,
            StartedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        var activeEntry = MakeActiveEncounter(encounterId.ToString(), userId, combatantId);
        var mapEntry = new MapEntry(
            20, 20,
            new Dictionary<string, Position> { [combatantId] = new Position(0, 0) },
            new List<string>());

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(activeEntry);
        mockRedis.Setup(r => r.IsDefeatedAsync(encounterId.ToString(), combatantId)).ReturnsAsync(false);
        mockRedis.Setup(r => r.GetMapAsync(encounterId.ToString())).ReturnsAsync(mapEntry);
        mockRedis.Setup(r => r.SetPlannedActionAsync(encounterId.ToString(), combatantId, It.IsAny<string>()))
                 .Returns(Task.CompletedTask);

        var service = new PlanningService(db, mockRedis.Object, NullLogger<PlanningService>.Instance);

        var action = new PlannedActionArray(new List<PlannedActionEntry>
        {
            new("move", new PositionDto(4, 4), null),
        });

        var result = await service.PlanActionAsync(joinCode, userId, action);

        Assert.True(result.Success);
        mockRedis.Verify(r => r.SetPlannedActionAsync(encounterId.ToString(), combatantId, It.IsAny<string>()), Times.Once());
    }

    [Fact]
    public async Task PlanAction_RejectsWhenNotInPlanningPhase()
    {
        await using var db = CreateDb();
        var sessionId = Guid.NewGuid();
        var encounterId = Guid.NewGuid();
        const string userId = "user-1";
        const string joinCode = "PLAN03";
        var combatantId = Guid.NewGuid().ToString();

        db.GameSessions.Add(new GameSession
        {
            Id = sessionId,
            CampaignId = Guid.NewGuid(),
            JoinCode = joinCode,
            StartedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        var resolveEntry = new ActiveEncounterEntry(
            encounterId.ToString(), "resolving", 1, DateTimeOffset.UtcNow.AddSeconds(30),
            new List<CombatantRef> { new(combatantId, userId) });

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(resolveEntry);

        var service = new PlanningService(db, mockRedis.Object, NullLogger<PlanningService>.Instance);

        var action = new PlannedActionArray(new List<PlannedActionEntry> { new("defend", null, null) });

        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.PlanActionAsync(joinCode, userId, action));

        Assert.True(ex.IsActionRejected);
        Assert.Contains("planning phase", ex.Message);
    }

    [Fact]
    public async Task PlanEnemyAction_RejectsNonGmUser()
    {
        await using var db = CreateDb();
        var campaignId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        const string joinCode = "ENM01";

        db.GameSessions.Add(new GameSession { Id = sessionId, CampaignId = campaignId, JoinCode = joinCode, StartedAt = DateTimeOffset.UtcNow });
        db.CampaignMembers.Add(new CampaignMember { Id = Guid.NewGuid(), CampaignId = campaignId, UserId = "player-1", Role = CampaignRole.Player });
        await db.SaveChangesAsync();

        var mockRedis = new Mock<IRedisGameState>();
        var service = new PlanningService(db, mockRedis.Object, NullLogger<PlanningService>.Instance);

        var action = new PlannedActionArray(new List<PlannedActionEntry> { new("defend", null, null) });
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.PlanEnemyActionAsync(joinCode, "player-1", Guid.NewGuid().ToString(), action));

        Assert.True(ex.IsActionRejected);
        Assert.Contains("Only the GM", ex.Message);
    }

    [Fact]
    public async Task PlanEnemyAction_RejectsPlayerCombatant()
    {
        await using var db = CreateDb();
        const string gmUserId = "gm-1";
        const string joinCode = "ENM02";
        var (sessionId, _) = await SetupGmSession(db, joinCode, gmUserId);

        var encounterId = Guid.NewGuid().ToString();
        var playerCombatantId = Guid.NewGuid().ToString();
        // Active encounter has that combatant as a PLAYER, not monster
        var activeEntry = new ActiveEncounterEntry(encounterId, "planning", 1,
            DateTimeOffset.UtcNow.AddSeconds(30),
            new List<CombatantRef> { new(playerCombatantId, "player-1", "player") });

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(activeEntry);

        var service = new PlanningService(db, mockRedis.Object, NullLogger<PlanningService>.Instance);

        var action = new PlannedActionArray(new List<PlannedActionEntry> { new("defend", null, null) });
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.PlanEnemyActionAsync(joinCode, gmUserId, playerCombatantId, action));

        Assert.True(ex.IsActionRejected);
        Assert.Contains("monster combatants", ex.Message);
    }

    [Fact]
    public async Task PlanEnemyAction_StoresDefendActionForMonster()
    {
        await using var db = CreateDb();
        const string gmUserId = "gm-1";
        const string joinCode = "ENM03";
        var (sessionId, _) = await SetupGmSession(db, joinCode, gmUserId);

        var encounterId = Guid.NewGuid().ToString();
        var monsterId = Guid.NewGuid().ToString();
        var activeEntry = MakeActiveEncounterWithMonster(encounterId, gmUserId, monsterId);

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(activeEntry);
        mockRedis.Setup(r => r.IsDefeatedAsync(encounterId, monsterId)).ReturnsAsync(false);
        mockRedis.Setup(r => r.SetPlannedActionAsync(encounterId, monsterId, It.IsAny<string>())).Returns(Task.CompletedTask);

        var service = new PlanningService(db, mockRedis.Object, NullLogger<PlanningService>.Instance);

        var action = new PlannedActionArray(new List<PlannedActionEntry> { new("defend", null, null) });
        var result = await service.PlanEnemyActionAsync(joinCode, gmUserId, monsterId, action);

        Assert.True(result.Success);
        mockRedis.Verify(r => r.SetPlannedActionAsync(encounterId, monsterId, It.IsAny<string>()), Times.Once());
    }

    [Fact]
    public async Task LockInEnemies_AssignsDefaultDefendToUnplannedMonster()
    {
        await using var db = CreateDb();
        const string gmUserId = "gm-1";
        const string joinCode = "LENM01";
        var (sessionId, _) = await SetupGmSession(db, joinCode, gmUserId);

        var encounterId = Guid.NewGuid().ToString();
        var monsterId = Guid.NewGuid().ToString();
        var activeEntry = MakeActiveEncounterWithMonster(encounterId, gmUserId, monsterId);

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(activeEntry);
        mockRedis.Setup(r => r.IsDefeatedAsync(encounterId, monsterId)).ReturnsAsync(false);
        mockRedis.Setup(r => r.HasPlannedActionAsync(encounterId, monsterId)).ReturnsAsync(false);
        mockRedis.Setup(r => r.SetPlannedActionAsync(encounterId, monsterId, It.IsAny<string>())).Returns(Task.CompletedTask);
        mockRedis.Setup(r => r.AddLockedInBatchAsync(encounterId, It.IsAny<IEnumerable<string>>())).Returns(Task.CompletedTask);
        mockRedis.Setup(r => r.IsLockedInAsync(encounterId, monsterId)).ReturnsAsync(true);

        var service = new PlanningService(db, mockRedis.Object, NullLogger<PlanningService>.Instance);

        var result = await service.LockInEnemiesAsync(joinCode, gmUserId);

        Assert.True(result.AllLockedIn);
        mockRedis.Verify(r => r.SetPlannedActionAsync(encounterId, monsterId, It.Is<string>(s => s.Contains("defend"))), Times.Once());
        mockRedis.Verify(r => r.AddLockedInBatchAsync(encounterId, It.Is<IEnumerable<string>>(ids => ids.Contains(monsterId))), Times.Once());
    }

    [Fact]
    public async Task LockInEnemies_SkipsDefeatedMonsters()
    {
        await using var db = CreateDb();
        const string gmUserId = "gm-1";
        const string joinCode = "LENM02";
        var (sessionId, _) = await SetupGmSession(db, joinCode, gmUserId);

        var encounterId = Guid.NewGuid().ToString();
        var deadMonsterId = Guid.NewGuid().ToString();
        var aliveMonsterId = Guid.NewGuid().ToString();
        var activeEntry = new ActiveEncounterEntry(encounterId, "planning", 1,
            DateTimeOffset.UtcNow.AddSeconds(30), new List<CombatantRef>
            {
                new(deadMonsterId, gmUserId, "monster"),
                new(aliveMonsterId, gmUserId, "monster"),
            });

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(activeEntry);
        mockRedis.Setup(r => r.IsDefeatedAsync(encounterId, deadMonsterId)).ReturnsAsync(true);
        mockRedis.Setup(r => r.IsDefeatedAsync(encounterId, aliveMonsterId)).ReturnsAsync(false);
        mockRedis.Setup(r => r.HasPlannedActionAsync(encounterId, aliveMonsterId)).ReturnsAsync(true);
        mockRedis.Setup(r => r.AddLockedInBatchAsync(encounterId, It.IsAny<IEnumerable<string>>())).Returns(Task.CompletedTask);
        mockRedis.Setup(r => r.IsLockedInAsync(encounterId, deadMonsterId)).ReturnsAsync(false);
        mockRedis.Setup(r => r.IsLockedInAsync(encounterId, aliveMonsterId)).ReturnsAsync(true);

        var service = new PlanningService(db, mockRedis.Object, NullLogger<PlanningService>.Instance);

        await service.LockInEnemiesAsync(joinCode, gmUserId);

        // Defeated monster must NOT be locked in
        mockRedis.Verify(r => r.AddLockedInBatchAsync(encounterId,
            It.Is<IEnumerable<string>>(ids => ids.Contains(aliveMonsterId) && !ids.Contains(deadMonsterId))),
            Times.Once());
    }

    [Fact]
    public async Task ForceResolve_AssignsDefendAndLocksInUnplannedCombatants()
    {
        await using var db = CreateDb();
        const string gmUserId = "gm-1";
        const string joinCode = "FORCE01";
        var (sessionId, _) = await SetupGmSession(db, joinCode, gmUserId);

        var encounterId = Guid.NewGuid().ToString();
        var lockedCombatantId = Guid.NewGuid().ToString();
        var unlockedCombatantId = Guid.NewGuid().ToString();
        var activeEntry = new ActiveEncounterEntry(encounterId, "planning", 1,
            DateTimeOffset.UtcNow.AddSeconds(30), new List<CombatantRef>
            {
                new(lockedCombatantId, "player-1", "player"),
                new(unlockedCombatantId, "player-2", "player"),
            });

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(activeEntry);
        mockRedis.Setup(r => r.IsDefeatedAsync(It.IsAny<string>(), It.IsAny<string>())).ReturnsAsync(false);
        mockRedis.Setup(r => r.HasPlannedActionAsync(encounterId, lockedCombatantId)).ReturnsAsync(true);
        mockRedis.Setup(r => r.HasPlannedActionAsync(encounterId, unlockedCombatantId)).ReturnsAsync(false);
        mockRedis.Setup(r => r.IsLockedInAsync(encounterId, lockedCombatantId)).ReturnsAsync(true);
        mockRedis.Setup(r => r.IsLockedInAsync(encounterId, unlockedCombatantId)).ReturnsAsync(false);
        mockRedis.Setup(r => r.SetPlannedActionAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>())).Returns(Task.CompletedTask);
        mockRedis.Setup(r => r.AddLockedInBatchAsync(It.IsAny<string>(), It.IsAny<IEnumerable<string>>())).Returns(Task.CompletedTask);

        var service = new PlanningService(db, mockRedis.Object, NullLogger<PlanningService>.Instance);

        var result = await service.ForceResolveAsync(joinCode, gmUserId);

        Assert.True(result.AllLockedIn);
        // Only the unlocked combatant should get a defend action
        mockRedis.Verify(r => r.SetPlannedActionAsync(encounterId, unlockedCombatantId, It.Is<string>(s => s.Contains("defend"))), Times.Once());
        mockRedis.Verify(r => r.SetPlannedActionAsync(encounterId, lockedCombatantId, It.IsAny<string>()), Times.Never());
        // Only the unlocked combatant is batch-locked
        mockRedis.Verify(r => r.AddLockedInBatchAsync(encounterId,
            It.Is<IEnumerable<string>>(ids => ids.Contains(unlockedCombatantId) && !ids.Contains(lockedCombatantId))),
            Times.Once());
    }

    [Fact]
    public async Task LockIn_RejectsWithoutPlannedAction()
    {
        await using var db = CreateDb();
        var sessionId = Guid.NewGuid();
        var encounterId = Guid.NewGuid();
        const string userId = "user-1";
        const string joinCode = "LOCK01";
        var combatantId = Guid.NewGuid().ToString();

        db.GameSessions.Add(new GameSession
        {
            Id = sessionId,
            CampaignId = Guid.NewGuid(),
            JoinCode = joinCode,
            StartedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        var activeEntry = MakeActiveEncounter(encounterId.ToString(), userId, combatantId);

        var mockRedis = new Mock<IRedisGameState>();
        mockRedis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(activeEntry);
        mockRedis.Setup(r => r.HasPlannedActionAsync(encounterId.ToString(), combatantId)).ReturnsAsync(false);

        var service = new PlanningService(db, mockRedis.Object, NullLogger<PlanningService>.Instance);

        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.LockInAsync(joinCode, userId));

        Assert.True(ex.IsActionRejected);
        Assert.Contains("plan an action", ex.Message);
    }

    // ----- Several characters per user (Quick Battle) -----

    private sealed class PartyFixture
    {
        public const string UserId = "qb-user";
        public const string JoinCode = "PARTY1";
        public readonly AppDbContext Db;
        public readonly Guid SessionId = Guid.NewGuid();
        public readonly string EncounterId = Guid.NewGuid().ToString();
        public readonly string Bruiser = Guid.NewGuid().ToString();
        public readonly string Scout = Guid.NewGuid().ToString();
        public readonly string Goblin = Guid.NewGuid().ToString();
        public readonly Mock<IRedisGameState> Redis = new();
        public readonly Dictionary<string, string> Plans = [];
        public readonly HashSet<string> Locked = [];
        public readonly HashSet<string> Defeated = [];
        public readonly Dictionary<string, CombatantStatusEntry> Statuses = [];
        public readonly Dictionary<string, List<ActiveConditionValues>> Conditions = [];
        public readonly Dictionary<string, List<IntelEntry>> Intel = [];

        /// <summary>Puts a shipped condition on a combatant for this planning phase (3B.4 PR 3).</summary>
        public void Give(string id, string conditionId) =>
            (Conditions.TryGetValue(id, out var list) ? list : Conditions[id] = []).Add(new ActiveConditionValues
            {
                Condition = TestProfiles.Catalog.Abilities.Conditions.Find(conditionId)!.Copy(),
                RoundsLeft = 0,
            });

        /// <summary>Puts a combatant out of the fight with a status ("downed", "stable", "dead") (3B.5).</summary>
        public void SetStatus(string id, string status)
        {
            Defeated.Add(id);
            Statuses[id] = new CombatantStatusEntry(status, status == "downed" ? 2 : 0);
        }

        /// <param name="fog">Fog of war (3C PR 1): the encounter row is saved too, so the planner's view can be loaded.</param>
        /// <param name="intelSharing">"shared" or "callout" (3C PR 3).</param>
        /// <param name="round">The planning phase's round number.</param>
        public PartyFixture(bool fog = false, string intelSharing = "shared", int round = 1)
        {
            Db = CreateDb();
            Db.GameSessions.Add(new GameSession { Id = SessionId, CampaignId = Guid.NewGuid(), JoinCode = JoinCode, StartedAt = DateTimeOffset.UtcNow });
            var encounterGuid = Guid.Parse(EncounterId);
            if (fog) Db.Encounters.Add(new Encounter { Id = encounterGuid, GameSessionId = SessionId, FogOfWar = true });
            foreach (var (id, name, type) in new[] { (Bruiser, "Bruiser", "player"), (Scout, "Scout", "player"), (Goblin, "Goblin", "monster") })
                Db.EncounterCombatants.Add(new EncounterCombatant { Id = Guid.Parse(id), EncounterId = encounterGuid, UserId = UserId, CharacterName = name, CombatantType = type });
            Db.SaveChanges();

            // The user owns the goblin's row too (Quick Battle), but it's a monster: not theirs to plan.
            var active = new ActiveEncounterEntry(EncounterId, "planning", round, DateTimeOffset.UtcNow, new List<CombatantRef>
            {
                new(Bruiser, UserId, "player"),
                new(Scout, UserId, "player"),
                new(Goblin, UserId, "monster", IsAiControlled: true),
            }, PlanningTimerEnabled: false, FogOfWar: fog, IntelSharing: intelSharing);
            Redis.Setup(r => r.GetActiveEncounterAsync(SessionId.ToString())).ReturnsAsync(active);
            Redis.Setup(r => r.GetMapAsync(EncounterId)).ReturnsAsync(new MapEntry(20, 20, new Dictionary<string, Position>
            {
                [Bruiser] = new(8, 2), [Scout] = new(12, 2), [Goblin] = new(8, 14),
            }, []));
            Redis.Setup(r => r.IsDefeatedAsync(EncounterId, It.IsAny<string>())).ReturnsAsync((string _, string id) => Defeated.Contains(id));
            Redis.Setup(r => r.GetStatusAsync(EncounterId, It.IsAny<string>())).ReturnsAsync((string _, string id) => Statuses.GetValueOrDefault(id));
            Redis.Setup(r => r.HasPlannedActionAsync(EncounterId, It.IsAny<string>())).ReturnsAsync((string _, string id) => Plans.ContainsKey(id));
            Redis.Setup(r => r.SetPlannedActionAsync(EncounterId, It.IsAny<string>(), It.IsAny<string>()))
                .Callback<string, string, string>((_, id, json) => Plans[id] = json).Returns(Task.CompletedTask);
            Redis.Setup(r => r.IsLockedInAsync(EncounterId, It.IsAny<string>())).ReturnsAsync((string _, string id) => Locked.Contains(id));
            Redis.Setup(r => r.GetConditionsAsync(EncounterId, It.IsAny<string>()))
                .ReturnsAsync((string _, string id) => Conditions.TryGetValue(id, out var c) ? c : []);
            Redis.Setup(r => r.AddLockedInAsync(EncounterId, It.IsAny<string>()))
                .Callback<string, string>((_, id) => Locked.Add(id)).Returns(Task.CompletedTask);
            Redis.Setup(r => r.GetIntelAsync(EncounterId)).ReturnsAsync(() => Intel);
            Redis.Setup(r => r.AddLockedInBatchAsync(EncounterId, It.IsAny<IEnumerable<string>>()))
                .Callback<string, IEnumerable<string>>((_, ids) => Locked.UnionWith(ids)).Returns(Task.CompletedTask);
        }

        public PlanningService Service() => new(Db, Redis.Object, NullLogger<PlanningService>.Instance);

        /// <summary>Replaces the default open 20×20 map (and everyone's positions).</summary>
        public void SetMap(MapEntry map) => Redis.Setup(r => r.GetMapAsync(EncounterId)).ReturnsAsync(map);
    }

    private static PlannedActionArray Move(int x, int y) => new([new PlannedActionEntry("move", new PositionDto(x, y), null)]);
    private static PlannedActionArray Targeting(string type, string target) => new([new PlannedActionEntry(type, null, target)]);

    // ----- Fog of war: planning against what you know (3C PR 1, SPRINT_3C V9) -----

    [Fact]
    public async Task Fog_AnEnemyNobodyInThePlayersPartySees_IsAnUnknownTarget()
    {
        var f = new PartyFixture(fog: true); // the goblin is 12 cells from the bruiser, 12 from the scout; vision 8
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("ranged_attack", f.Goblin), f.Bruiser));
        Assert.Equal("Unknown target.", ex.Message);
        Assert.Empty(f.Plans);

        // The same words as an id that doesn't exist, so probing ids reveals nothing.
        var missing = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("ranged_attack", Guid.NewGuid().ToString()), f.Bruiser));
        Assert.Equal(ex.Message, missing.Message);
    }

    [Fact]
    public async Task Fog_AnEnemyOneOfTheirCharactersSees_CanBeTargeted_ByAnyOfThem()
    {
        var f = new PartyFixture(fog: true);
        f.SetMap(new MapEntry(20, 20, new Dictionary<string, Position>
        {
            [f.Bruiser] = new(8, 2), [f.Scout] = new(19, 19), [f.Goblin] = new(8, 9), // 7 from the bruiser
        }, []));
        await f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("ranged_attack", f.Goblin), f.Scout);
        Assert.Contains("ranged_attack", f.Plans[f.Scout]);
    }

    [Fact]
    public async Task Fog_AnUnseenEnemyDoesntBlockAPlannedPath()
    {
        // A one-cell corridor down column 8 with a thicket at (8, 3): the goblin at (8, 5) is out of the party's sight.
        var rows = Enumerable.Range(0, 20).Select(y =>
            new string(Enumerable.Range(0, 20).Select(x => x == 8 && y is >= 2 and <= 8 ? (y == 3 ? 'T' : '.') : '#').ToArray())).ToList();
        MapEntry Corridor(PartyFixture f) => new(20, 20, new Dictionary<string, Position>
        {
            [f.Bruiser] = new(8, 2), [f.Scout] = new(12, 2), [f.Goblin] = new(8, 5),
        }, [], Terrain: rows);

        // The planner doesn't know it's there: the plan is accepted (resolution blocks it, as always). Planning measures
        // plain moves against the map only; the filtered positions matter for Charge's estimate.
        var fogged = new PartyFixture(fog: true);
        fogged.SetMap(Corridor(fogged));
        await fogged.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Move(8, 7), fogged.Bruiser);
        Assert.Contains("move", fogged.Plans[fogged.Bruiser]);
    }

    // ----- Information sharing (3C PR 3, SPRINT_3C S2, S5) -----

    private static PlannedActionArray Queue(params PlannedActionEntry[] entries) => new(entries.ToList());

    [Theory]
    [InlineData(false, "shared")]
    [InlineData(true, "shared")]
    public async Task CallOut_IsRefused_UnlessTheEncounterUsesCallouts(bool fog, string intel)
    {
        var f = new PartyFixture(fog, intel);
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Queue(new PlannedActionEntry("call_out", null, null)), f.Bruiser));
        Assert.Equal("Call Out isn't used in this encounter.", ex.Message);
    }

    [Fact]
    public async Task CallOut_InACalloutEncounter_IsStored_AndCostsOneAp()
    {
        var f = new PartyFixture(fog: true, intelSharing: "callout");
        await f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId,
            Queue(new PlannedActionEntry("call_out", null, null), new PlannedActionEntry("move", new PositionDto(8, 4), null), new PlannedActionEntry("defend", null, null)), f.Bruiser);
        Assert.Contains("call_out", f.Plans[f.Bruiser]);
    }

    [Fact]
    public async Task Fog_AnEnemyKnownFromLastRoundsIntel_CanBeTargeted_ButOlderIntelCant()
    {
        // The goblin is out of the party's sight; a Call Out last round (round 2) put it on the player's map.
        var f = new PartyFixture(fog: true, intelSharing: "callout", round: 3);
        f.Intel[$"user:{PartyFixture.UserId}"] = [new IntelEntry(f.Goblin, "Goblin", new Position(8, 13), 2, 0, "reported", "Ally")];
        await f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("ranged_attack", f.Goblin), f.Bruiser);
        Assert.Contains("ranged_attack", f.Plans[f.Bruiser]);

        var stale = new PartyFixture(fog: true, intelSharing: "callout", round: 4);
        stale.Intel[$"user:{PartyFixture.UserId}"] = [new IntelEntry(stale.Goblin, "Goblin", new Position(8, 13), 2, 0, "reported", "Ally")];
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => stale.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("ranged_attack", stale.Goblin), stale.Bruiser));
        Assert.Equal("Unknown target.", ex.Message);
    }

    [Fact]
    public async Task Fog_AnIntelTargetThatDiedOutOfSight_IsStillAccepted()
    {
        // The planner can't know it died: rejecting it as defeated would tell them. The resolver wastes the attack.
        var f = new PartyFixture(fog: true, round: 3);
        f.SetStatus(f.Goblin, "dead");
        f.Intel["party"] = [new IntelEntry(f.Goblin, "Goblin", new Position(8, 13), 2, 0, "seen")];
        await f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("ranged_attack", f.Goblin), f.Bruiser);
        Assert.Contains("ranged_attack", f.Plans[f.Bruiser]);
    }

    // ----- Conditions at planning (3B.4 PR 3) -----

    [Fact]
    public async Task PlanAction_ForAStunnedCharacter_IsRejected_EvenAnEmptyPlan()
    {
        var f = new PartyFixture();
        f.Give(f.Bruiser, "stunned");
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("ranged_attack", f.Goblin), f.Bruiser));
        Assert.Equal("Bruiser is Stunned and can't act this round.", ex.Message);
        await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, new PlannedActionArray([]), f.Bruiser));
        Assert.Empty(f.Plans);
    }

    [Fact]
    public async Task PlanAction_ForARootedCharacter_RejectsAMove_ButAllowsAnAttack()
    {
        var f = new PartyFixture();
        f.Give(f.Bruiser, "rooted");
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Move(8, 3), f.Bruiser));
        Assert.Equal("This combatant is Rooted and can't move.", ex.Message);

        await f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("ranged_attack", f.Goblin), f.Bruiser);
        Assert.Contains("ranged_attack", f.Plans[f.Bruiser]);
    }

    [Fact]
    public async Task PlanAction_UsesTheEffectiveBudgets()
    {
        var f = new PartyFixture();
        f.Give(f.Bruiser, "weakened");
        f.Give(f.Scout, "slowed");
        var attacks = new PlannedActionArray([new("ranged_attack", null, f.Goblin), new("ranged_attack", null, f.Goblin)]);
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, attacks, f.Bruiser));
        Assert.Contains("only 3 AP are available", ex.Message);

        var walk = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Move(12, 7), f.Scout));
        Assert.Contains($"you have {TestProfiles.Values().MovementRange - 2} left", walk.Message);
    }

    [Fact]
    public async Task LockIn_SkipsAStunnedCharacter_AndIsANoOpWhenEveryoneIsStunned()
    {
        var f = new PartyFixture();
        f.Give(f.Scout, "stunned");
        await f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Move(8, 5), f.Bruiser);
        var result = await f.Service().LockInAsync(PartyFixture.JoinCode, PartyFixture.UserId);
        Assert.Equal(["Bruiser"], result.LockedInNames);
        Assert.False(f.Plans.ContainsKey(f.Scout)); // not defaulted to defend

        var g = new PartyFixture();
        g.Give(g.Bruiser, "stunned");
        g.Give(g.Scout, "stunned");
        var none = await g.Service().LockInAsync(PartyFixture.JoinCode, PartyFixture.UserId);
        Assert.Empty(none.LockedInNames!);
        Assert.False(none.AllLockedIn);
        Assert.Empty(g.Plans);
    }

    // ----- Stabilize and finishing blows (3B.5) -----

    [Fact]
    public async Task Stabilize_ADownedAlly_IsStored()
    {
        var f = new PartyFixture();
        f.SetStatus(f.Scout, "downed");
        await f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("stabilize", f.Scout), f.Bruiser);
        Assert.Contains("stabilize", f.Plans[f.Bruiser]);
    }

    [Theory]
    [InlineData(null, "Only a downed ally")]      // standing
    [InlineData("stable", "Only a downed ally")]
    [InlineData("dead", "Only a downed ally")]
    public async Task Stabilize_SomeoneNotBleedingOut_IsRejected(string? status, string message)
    {
        var f = new PartyFixture();
        if (status is not null) f.SetStatus(f.Scout, status);
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("stabilize", f.Scout), f.Bruiser));
        Assert.Contains(message, ex.Message);
    }

    [Fact]
    public async Task Stabilize_AnEnemy_IsRejected()
    {
        var f = new PartyFixture();
        f.SetStatus(f.Goblin, "downed");
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("stabilize", f.Goblin), f.Bruiser));
        Assert.Contains("only stabilize an ally", ex.Message);
    }

    [Fact]
    public async Task Attack_OnADownedTarget_IsAllowed_ButNotOnTheDead()
    {
        var f = new PartyFixture();
        f.SetStatus(f.Goblin, "downed");
        await f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("ranged_attack", f.Goblin), f.Bruiser);
        Assert.Contains("ranged_attack", f.Plans[f.Bruiser]);

        f.SetStatus(f.Goblin, "dead");
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Targeting("ranged_attack", f.Goblin), f.Scout));
        Assert.Contains("already defeated", ex.Message);
    }

    [Fact]
    public async Task PlanAction_ForOneOfSeveralOwnedCharacters_StoresItUnderThatCharacter()
    {
        var f = new PartyFixture();
        await f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Move(12, 5), f.Scout);
        Assert.Equal([f.Scout], f.Plans.Keys);
    }

    [Fact]
    public async Task PlanAction_WithSeveralCharactersButNoCombatantId_IsRejected()
    {
        var f = new PartyFixture();
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Move(8, 5)));
        Assert.Contains("several characters", ex.Message);
    }

    [Fact]
    public async Task PlanAction_ForAMonsterTheUserOwnsTheRowOf_IsRejected()
    {
        var f = new PartyFixture();
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Move(8, 12), f.Goblin));
        Assert.Contains("don't control", ex.Message);
        Assert.Empty(f.Plans);
    }

    [Fact]
    public async Task PlanAction_ForSomeoneElsesCharacter_IsRejected()
    {
        var f = new PartyFixture();
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().PlanActionAsync(PartyFixture.JoinCode, "another-user", Move(8, 5), f.Bruiser));
        Assert.Contains("not in this encounter", ex.Message);
    }

    [Fact]
    public async Task LockIn_LocksEveryLivingCharacter_UnplannedOnesDefend()
    {
        var f = new PartyFixture();
        await f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Move(8, 5), f.Bruiser);
        f.Locked.Add(f.Goblin); // AI already locked in

        var result = await f.Service().LockInAsync(PartyFixture.JoinCode, PartyFixture.UserId);

        Assert.True(result.AllLockedIn);
        Assert.Equal(["Bruiser", "Scout"], result.LockedInNames);
        Assert.Contains("defend", f.Plans[f.Scout]);
        Assert.Contains(f.Bruiser, f.Locked);
        Assert.Contains(f.Scout, f.Locked);
    }

    [Fact]
    public async Task LockIn_SkipsDefeatedCharacters()
    {
        var f = new PartyFixture();
        f.Defeated.Add(f.Scout);
        await f.Service().PlanActionAsync(PartyFixture.JoinCode, PartyFixture.UserId, Move(8, 5), f.Bruiser);

        var result = await f.Service().LockInAsync(PartyFixture.JoinCode, PartyFixture.UserId);

        Assert.Equal(["Bruiser"], result.LockedInNames);
        Assert.DoesNotContain(f.Scout, f.Locked);
        Assert.False(f.Plans.ContainsKey(f.Scout));
    }

    [Fact]
    public async Task LockIn_WithNothingPlanned_IsRejected()
    {
        var f = new PartyFixture();
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => f.Service().LockInAsync(PartyFixture.JoinCode, PartyFixture.UserId));
        Assert.Contains("plan an action", ex.Message);
        Assert.Empty(f.Locked);
    }

    // ----- Abilities (3B.3) -----

    /// <summary>A Bruiser (Power Strike, Cleave) at (5, 5), an ally next to it and a goblin next to it.</summary>
    private static async Task<(PlanningService Service, Mock<IRedisGameState> Redis, string JoinCode, string Hero, string Ally, string Goblin)> SetupAbilityUser(
        AppDbContext db, string profile = "bruiser")
    {
        var sessionId = Guid.NewGuid();
        var encounterId = Guid.NewGuid();
        Guid hero = Guid.NewGuid(), ally = Guid.NewGuid(), goblin = Guid.NewGuid();
        const string joinCode = "ABIL01";
        db.GameSessions.Add(new GameSession { Id = sessionId, CampaignId = Guid.NewGuid(), JoinCode = joinCode, StartedAt = DateTimeOffset.UtcNow });
        db.EncounterCombatants.Add(new EncounterCombatant
        {
            Id = hero, EncounterId = encounterId, UserId = "user-1", CharacterName = "Bruiser",
            CombatantType = "player", Profile = TestProfiles.Catalog.Find(profile)!.Snapshot(),
        });
        await db.SaveChangesAsync();

        string h = hero.ToString(), a = ally.ToString(), g = goblin.ToString(), e = encounterId.ToString();
        var redis = new Mock<IRedisGameState>();
        redis.Setup(r => r.GetActiveEncounterAsync(sessionId.ToString())).ReturnsAsync(new ActiveEncounterEntry(
            e, "planning", 1, DateTimeOffset.UtcNow.AddSeconds(30),
            [new CombatantRef(h, "user-1"), new CombatantRef(a, "user-2"), new CombatantRef(g, "gm", "monster")]));
        redis.Setup(r => r.GetMapAsync(e)).ReturnsAsync(new MapEntry(20, 20, new Dictionary<string, Position>
        {
            [h] = new Position(5, 5), [a] = new Position(4, 5), [g] = new Position(5, 6),
        }, []));
        redis.Setup(r => r.GetCooldownsAsync(e, h)).ReturnsAsync(new Dictionary<string, int>());
        return (new PlanningService(db, redis.Object, NullLogger<PlanningService>.Instance), redis, joinCode, h, a, g);
    }

    private static PlannedActionArray UseAbility(string abilityId, string? targetId) =>
        new([new PlannedActionEntry("ability", null, targetId, abilityId)]);

    [Fact]
    public async Task PlanAction_AcceptsAnAbilityOnAnEnemy_AndStoresItsId()
    {
        await using var db = CreateDb();
        var (service, redis, joinCode, hero, _, goblin) = await SetupAbilityUser(db);
        string? stored = null;
        redis.Setup(r => r.SetPlannedActionAsync(It.IsAny<string>(), hero, It.IsAny<string>()))
            .Callback<string, string, string>((_, _, json) => stored = json)
            .Returns(Task.CompletedTask);

        var result = await service.PlanActionAsync(joinCode, "user-1", UseAbility("power_strike", goblin));

        Assert.True(result.Success);
        Assert.Contains("\"abilityId\":\"power_strike\"", stored);
    }

    [Theory]
    [InlineData(1, "Power Strike is on cooldown for 1 more round.")]
    [InlineData(2, "Power Strike is on cooldown for 2 more rounds.")]
    public async Task PlanAction_RejectsAnAbilityOnCooldown(int left, string expected)
    {
        await using var db = CreateDb();
        var (service, redis, joinCode, hero, _, goblin) = await SetupAbilityUser(db);
        redis.Setup(r => r.GetCooldownsAsync(It.IsAny<string>(), hero))
            .ReturnsAsync(new Dictionary<string, int> { ["power_strike"] = left });

        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.PlanActionAsync(joinCode, "user-1", UseAbility("power_strike", goblin)));
        Assert.True(ex.IsActionRejected);
        Assert.Equal(expected, ex.Message);
    }

    [Theory]
    [InlineData("firebolt", "goblin", "This combatant doesn't have the ability 'firebolt'.")]
    [InlineData("power_strike", "ally", "Power Strike can only target enemies.")]
    [InlineData("power_strike", "self", "You cannot target yourself with Power Strike.")]
    [InlineData("power_strike", null, "Power Strike needs one target.")]
    [InlineData("", "goblin", "Ability action requires an ability ID.")]
    public async Task PlanAction_RejectsInvalidAbilityPlans(string abilityId, string? target, string expected)
    {
        await using var db = CreateDb();
        var (service, _, joinCode, hero, ally, goblin) = await SetupAbilityUser(db);
        var targetId = target switch { "goblin" => goblin, "ally" => ally, "self" => hero, _ => null };

        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.PlanActionAsync(joinCode, "user-1", UseAbility(abilityId, targetId)));
        Assert.True(ex.IsActionRejected);
        Assert.Equal(expected, ex.Message);
    }

    [Fact]
    public async Task PlanAction_RejectsAnAbilityPlusMoreThanTheApLeft()
    {
        await using var db = CreateDb();
        var (service, _, joinCode, _, _, goblin) = await SetupAbilityUser(db);
        // Bruiser: 4 AP. Power Strike 3 + melee 2 = 5.
        var plan = new PlannedActionArray([
            new PlannedActionEntry("ability", null, goblin, "power_strike"),
            new PlannedActionEntry("melee_attack", null, goblin),
        ]);

        var ex = await Assert.ThrowsAsync<GameActionException>(() => service.PlanActionAsync(joinCode, "user-1", plan));
        Assert.Contains("Not enough AP: this plan costs 5 AP but only 4 AP are available.", ex.Message);
    }

    // ----- Movement abilities (3B.3 PR 3) -----

    [Fact]
    public async Task PlanAction_AcceptsADashBeyondTheMovementBudget()
    {
        await using var db = CreateDb();
        var (service, _, joinCode, _, _, _) = await SetupAbilityUser(db, "scout");
        // Scout: 8 cells of movement, then Dash's own 3.
        var plan = new PlannedActionArray([
            new PlannedActionEntry("move", new PositionDto(13, 5), null),
            new PlannedActionEntry("ability", new PositionDto(16, 5), null, "dash"),
        ]);

        Assert.True((await service.PlanActionAsync(joinCode, "user-1", plan)).Success);
    }

    [Theory]
    [InlineData(17, "Dash moves at most 3 movement; (17, 5) costs 4.")]
    [InlineData(null, "Dash needs a target cell.")]
    public async Task PlanAction_RejectsABadDash(int? x, string expected)
    {
        await using var db = CreateDb();
        var (service, _, joinCode, _, _, _) = await SetupAbilityUser(db, "scout");
        var plan = new PlannedActionArray([
            new PlannedActionEntry("move", new PositionDto(13, 5), null),
            new PlannedActionEntry("ability", x is { } cx ? new PositionDto(cx, 5) : null, null, "dash"),
        ]);

        var ex = await Assert.ThrowsAsync<GameActionException>(() => service.PlanActionAsync(joinCode, "user-1", plan));
        Assert.Equal(expected, ex.Message);
    }

    // ----- Multi-target & healing (3B.3 PR 2) -----

    private static PlannedActionArray UseAbilityOn(string abilityId, params string[] targetIds) =>
        new([new PlannedActionEntry("ability", null, null, abilityId, targetIds)]);

    [Fact]
    public async Task PlanAction_AcceptsCleaveWithNoTarget_AndRejectsOneWithATarget()
    {
        await using var db = CreateDb();
        var (service, _, joinCode, _, _, goblin) = await SetupAbilityUser(db);

        Assert.True((await service.PlanActionAsync(joinCode, "user-1", UseAbility("cleave", null))).Success);
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.PlanActionAsync(joinCode, "user-1", UseAbility("cleave", goblin)));
        Assert.Equal("Cleave doesn't take a target.", ex.Message);
    }

    [Fact]
    public async Task PlanAction_TwinShot_ChecksEveryTarget()
    {
        await using var db = CreateDb();
        var (service, redis, joinCode, hero, ally, goblin) = await SetupAbilityUser(db, "scout");
        string? stored = null;
        redis.Setup(r => r.SetPlannedActionAsync(It.IsAny<string>(), hero, It.IsAny<string>()))
            .Callback<string, string, string>((_, _, json) => stored = json)
            .Returns(Task.CompletedTask);

        Assert.True((await service.PlanActionAsync(joinCode, "user-1", UseAbilityOn("twin_shot", goblin))).Success);
        Assert.Contains($"\"targetCombatantIds\":[\"{goblin}\"]", stored);

        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.PlanActionAsync(joinCode, "user-1", UseAbilityOn("twin_shot", goblin, ally)));
        Assert.Equal("Twin Shot can only target enemies.", ex.Message);
        ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.PlanActionAsync(joinCode, "user-1", UseAbilityOn("twin_shot", goblin, goblin)));
        Assert.Equal("Twin Shot can't target the same combatant twice.", ex.Message);
    }

    [Theory]
    [InlineData("ally", null)]
    [InlineData("self", null)]
    [InlineData("goblin", "Mend can only target allies.")]
    public async Task PlanAction_Mend_TargetsAlliesAndYourself(string target, string? expected)
    {
        await using var db = CreateDb();
        var (service, _, joinCode, hero, ally, goblin) = await SetupAbilityUser(db, "skirmisher");
        var targetId = target switch { "goblin" => goblin, "ally" => ally, _ => hero };

        if (expected is null)
        {
            Assert.True((await service.PlanActionAsync(joinCode, "user-1", UseAbility("mend", targetId))).Success);
            return;
        }
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.PlanActionAsync(joinCode, "user-1", UseAbility("mend", targetId)));
        Assert.Equal(expected, ex.Message);
    }

    [Fact]
    public async Task PlanAction_Mend_OnADownedAlly_IsAllowed_ButNotOnADeadOne()
    {
        await using var db = CreateDb();
        var (service, redis, joinCode, _, ally, _) = await SetupAbilityUser(db, "skirmisher");
        redis.Setup(r => r.IsDefeatedAsync(It.IsAny<string>(), ally)).ReturnsAsync(true);
        redis.Setup(r => r.GetStatusAsync(It.IsAny<string>(), ally)).ReturnsAsync(new CombatantStatusEntry("downed", 2));

        Assert.True((await service.PlanActionAsync(joinCode, "user-1", UseAbility("mend", ally))).Success);

        redis.Setup(r => r.GetStatusAsync(It.IsAny<string>(), ally)).ReturnsAsync(new CombatantStatusEntry("dead", 0));
        var ex = await Assert.ThrowsAsync<GameActionException>(
            () => service.PlanActionAsync(joinCode, "user-1", UseAbility("mend", ally)));
        Assert.Equal("Target is already defeated.", ex.Message);
    }
}
