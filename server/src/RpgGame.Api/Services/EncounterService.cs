using Microsoft.EntityFrameworkCore;
using RpgGame.Api.CombatProfiles;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Maps;
using RpgGame.Api.Models;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;
using System.Text.Json;

namespace RpgGame.Api.Services;

public class EncounterService(
    AppDbContext db,
    IRedisGameState redisState,
    CombatProfileCatalog profiles,
    ILogger<EncounterService> logger,
    MapCatalog? maps = null) : IEncounterService
{

    public async Task<EncounterStartedResult> StartEncounterAsync(
        string joinCode, string userId, string? mapId = null, bool fogOfWar = false, string? intelSharing = null)
    {
        // How allies share sight (3C.2, SPRINT_3C S1): only meaningful with fog; without it everyone sees everything.
        var intel = string.IsNullOrWhiteSpace(intelSharing) ? IntelSharingModes.Shared : intelSharing.Trim();
        if (!IntelSharingModes.IsValid(intel))
            throw new GameActionException($"Unknown intel sharing mode '{intelSharing}'.", isActionRejected: true);
        if (!fogOfWar) intel = IntelSharingModes.Shared;

        var gameSession = await db.GameSessions.FirstOrDefaultAsync(s => s.JoinCode == joinCode)
            ?? throw new GameActionException("Invalid join code.");

        var member = await db.CampaignMembers
            .FirstOrDefaultAsync(m => m.CampaignId == gameSession.CampaignId && m.UserId == userId);

        if (member is null || member.Role != CampaignRole.Gm)
            throw new GameActionException("Only the GM can start an encounter.");

        var activeEncounter = await db.Encounters
            .FirstOrDefaultAsync(e => e.GameSessionId == gameSession.Id && e.Status == EncounterStatus.Active);

        if (activeEncounter is not null)
            throw new GameActionException("An encounter is already active for this session.");

        // The GM's map (3M.2, SPRINT_3M M7): a map file, or a blank 20×20 grid.
        MapDefinition? mapFile = null;
        if (!string.IsNullOrWhiteSpace(mapId))
            mapFile = maps?.Find(mapId.Trim())
                ?? throw new GameActionException($"Unknown map '{mapId}'.", isActionRejected: true);

        var sessionId = gameSession.Id.ToString();
        var playerEntries = await redisState.GetPlayersAsync(sessionId);

        if (playerEntries.Count == 0)
            throw new GameActionException("No players are connected.");

        var charIds = playerEntries.Values
            .Where(p => !string.IsNullOrEmpty(p.CharacterId))
            .Select(p => GuidParser.TryParse(p.CharacterId))
            .Where(id => id is not null)
            .Select(id => id!.Value)
            .ToList();

        // The re-check (SPRINT_H2_1 P5) and the insert share one transaction: two GMs starting at once can't both take a
        // character. Serializable makes Postgres refuse the second; the in-memory test database has no transactions.
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable)
            : null;

        var characterMap = await db.Characters
            .Where(c => charIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id);

        var busy = await CharacterEncounters.ActiveAsync(db, characterMap.Keys.ToList());
        if (busy.Count > 0)
            throw new GameActionException(CharacterEncounters.StillInBattle(characterMap[busy.Keys.First()].Name));

        var combatants = new List<EncounterCombatant>();
        var startHp = new Dictionary<EncounterCombatant, int>();

        foreach (var (playerId, playerEntry) in playerEntries)
        {
            if (string.IsNullOrEmpty(playerEntry.CharacterId)) continue;
            var charId = GuidParser.TryParse(playerEntry.CharacterId);
            if (charId is null) continue;
            if (!characterMap.TryGetValue(charId.Value, out var character)) continue;

            // Built from the character's class, level, choices and injuries (SPRINT_H2_1 P4). A row that can't be built
            // fails here, loudly, naming the character.
            CombatProfileValues profile;
            try { profile = Progression.CharacterBuild.For(character, profiles.Classes); }
            catch (Progression.CharacterBuildException ex)
            {
                throw new GameActionException($"{character.Name} can't fight: {ex.Message}");
            }

            var combatant = new EncounterCombatant
            {
                Id = Guid.NewGuid(),
                UserId = playerId,
                CharacterId = charId.Value,
                CharacterName = character.Name,
                CombatantType = "player",
                Profile = profile,
            };
            combatants.Add(combatant);
            // Their HP from the last battle (null: full), capped at the built max and at least 1.
            startHp[combatant] = Progression.CharacterBuild.CurrentHp(character.CurrentHp, profile.MaxHp);
        }

        if (combatants.Count == 0)
            throw new GameActionException("No players with characters are connected.");

        // Inject any monsters staged before the encounter was started
        var pendingMonsters = await redisState.GetPendingMonstersAsync(sessionId);
        var hiddenMonsters = new HashSet<EncounterCombatant>();
        foreach (var pending in pendingMonsters)
        {
            var monster = new EncounterCombatant
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                CharacterId = null,
                CharacterName = pending.Name,
                CombatantType = "monster",
                IsAiControlled = pending.IsAiControlled,
                Profile = (profiles.Find(pending.Profile) ?? profiles.DefaultEnemy).Snapshot(),
            };
            combatants.Add(monster);
            // Hidden only means something when players can't see everything (3C.3, SPRINT_3C H2).
            if (pending.Hidden && fogOfWar) hiddenMonsters.Add(monster);
        }

        for (var i = 0; i < combatants.Count; i++) combatants[i].SortOrder = i;

        var encounter = new Encounter
        {
            Id = Guid.NewGuid(),
            GameSessionId = gameSession.Id,
            Status = EncounterStatus.Active,
            RoundNumber = 1,
            StartedAt = DateTimeOffset.UtcNow,
            MapId = mapFile?.Id,
            FogOfWar = fogOfWar,
            IntelSharing = intel,
            Combatants = combatants,
        };

        db.Encounters.Add(encounter);
        try
        {
            await db.SaveChangesAsync();
            if (tx is not null) await tx.CommitAsync();
        }
        catch (Exception ex) when (ex.GetBaseException() is Npgsql.PostgresException { SqlState: "40001" })
        {
            throw new GameActionException("Another battle took one of these characters just now. Try again.");
        }

        var battleMap = mapFile?.Map ?? RpgGame.Rules.BattleMap.Open(20, 20);
        var positions = new Dictionary<string, Position>();
        var playerCombatants = combatants.Where(c => c.CombatantType == "player").ToList();
        var monsterCombatants = combatants.Where(c => c.CombatantType == "monster").ToList();
        var taken = new HashSet<RpgGame.Rules.GridPosition>();
        var playerCells = SpawnPlacement.Place(battleMap, mapFile?.PartySpawns ?? [], playerCombatants.Count, row: 0, taken);
        var monsterCells = SpawnPlacement.Place(battleMap, mapFile?.EnemySpawns ?? [], monsterCombatants.Count, row: battleMap.Height - 1, taken);
        for (int i = 0; i < playerCombatants.Count; i++)
            positions[playerCombatants[i].Id.ToString()] = new Position(playerCells[i].X, playerCells[i].Y);
        for (int i = 0; i < monsterCombatants.Count; i++)
            positions[monsterCombatants[i].Id.ToString()] = new Position(monsterCells[i].X, monsterCells[i].Y);

        var mapEntry = new MapEntry(battleMap.Width, battleMap.Height, positions, new List<string>(),
            MapId: mapFile?.Id, Terrain: mapFile is null ? null : battleMap.Terrain.ToList(),
            LeyPoints: battleMap.LeySpecs.Count == 0 ? null : battleMap.LeySpecs.Select(Maps.LeyPointFile.ToEntry).ToList(),
            Heights: battleMap.Heights?.ToList());

        // Characters start at their saved HP; monsters at their profile's full HP.
        var starts = combatants.Select(c => new CombatantStart(
            c, startHp.TryGetValue(c, out var hp) ? hp : c.Profile!.MaxHp, hiddenMonsters.Contains(c))).ToList();

        var result = await EncounterLaunch.PublishAsync(
            redisState, gameSession.Id, encounter, starts, mapEntry, planningTimerEnabled: true, mapName: mapFile?.Name,
            gmUserId: userId);

        await redisState.ClearPendingMonstersAsync(sessionId);

        return result;
    }

    public async Task<AddMonsterResult> AddMonsterAsync(
        string joinCode, string gmUserId, string monsterName, bool isAiControlled, string? profileId = null, bool hidden = false)
    {
        logger.LogInformation("AddMonster: joinCode={JoinCode} gmUserId={GmUserId} monsterName={MonsterName}", joinCode, gmUserId, monsterName);

        var gameSession = await db.GameSessions.FirstOrDefaultAsync(s => s.JoinCode == joinCode)
            ?? throw new GameActionException("Invalid join code.", isActionRejected: true);

        var member = await db.CampaignMembers
            .FirstOrDefaultAsync(m => m.CampaignId == gameSession.CampaignId && m.UserId == gmUserId);

        if (member is null || member.Role != CampaignRole.Gm)
            throw new GameActionException("Only the GM can add monsters.", isActionRejected: true);

        logger.LogInformation("AddMonster: GM validated, sessionId={SessionId}", gameSession.Id);

        var trimmedName = string.IsNullOrWhiteSpace(monsterName) ? "Monster" : monsterName.Trim();
        var profile = string.IsNullOrWhiteSpace(profileId)
            ? profiles.DefaultEnemy
            : profiles.Find(profileId.Trim())
              ?? throw new GameActionException($"Unknown combat profile '{profileId}'.", isActionRejected: true);
        var sessionId = gameSession.Id.ToString();
        var activeEncounter = await redisState.GetActiveEncounterAsync(sessionId);

        if (activeEncounter is null)
        {
            await redisState.AddPendingMonsterAsync(sessionId, new PendingMonster(trimmedName, isAiControlled, profile.Id, hidden));
            var staged = new EncounterCombatant
            {
                Id = Guid.NewGuid(), // temporary: the real row is created when the encounter starts
                UserId = gmUserId,
                CharacterName = trimmedName,
                CombatantType = "monster",
                IsAiControlled = isAiControlled,
                Profile = profile.Snapshot(),
            };
            var tempDto = CombatantDtos.Planning(staged, profile.MaxHp, hidden: hidden);
            logger.LogInformation("AddMonster: no active encounter — staged pending monster '{Name}'", trimmedName);
            return new AddMonsterResult(gameSession.Id, "", tempDto, new PositionDto(0, 0));
        }

        logger.LogInformation("AddMonster: activeEncounter found, encounterId={EncounterId} phase={Phase} combatantCount={Count}",
            activeEncounter.EncounterId, activeEncounter.RoundPhase, activeEncounter.Combatants.Count);

        if (activeEncounter.RoundPhase != "planning")
            throw new GameActionException("Monsters can only be added during the planning phase.", isActionRejected: true);

        var encounterGuid = GuidParser.TryParse(activeEncounter.EncounterId)
            ?? throw new GameActionException("Invalid encounter ID.", isActionRejected: true);

        var lastSortOrder = await db.EncounterCombatants
            .Where(c => c.EncounterId == encounterGuid)
            .MaxAsync(c => (int?)c.SortOrder) ?? -1;

        var monster = new EncounterCombatant
        {
            Id = Guid.NewGuid(),
            EncounterId = encounterGuid,
            SortOrder = lastSortOrder + 1, // added mid-fight: after everyone else
            UserId = gmUserId,
            CharacterId = null,
            CharacterName = trimmedName,
            CombatantType = "monster",
            IsAiControlled = isAiControlled,
            Profile = profile.Snapshot(),
        };

        db.EncounterCombatants.Add(monster);
        await db.SaveChangesAsync();

        var monsterId = monster.Id.ToString();
        logger.LogInformation("AddMonster: monster saved to DB, monsterId={MonsterId}", monsterId);

        // Find spawn position: scan y=19 downward, x=0 rightward
        var map = await redisState.GetMapAsync(activeEncounter.EncounterId)
            ?? throw new GameActionException("Map data not found.", isActionRejected: true);

        var occupied = new HashSet<(int, int)>(map.Positions.Values.Select(p => (p.X, p.Y)));
        logger.LogInformation("AddMonster: map found, occupiedCells={Count}", occupied.Count);

        var battleMap = map.ToBattleMap();
        Position? spawnPos = null;
        for (int y = map.GridHeight - 1; y >= 0 && spawnPos is null; y--)
            for (int x = 0; x < map.GridWidth && spawnPos is null; x++)
                if (!occupied.Contains((x, y)) && battleMap.IsPassable(new RpgGame.Rules.GridPosition(x, y)))
                    spawnPos = new Position(x, y);

        spawnPos ??= new Position(0, 0); // fallback if grid is completely full
        logger.LogInformation("AddMonster: spawn position=({X},{Y})", spawnPos.X, spawnPos.Y);

        // Update Redis map
        map.Positions[monsterId] = spawnPos;
        await redisState.SetMapAsync(activeEncounter.EncounterId, map);

        // Seed monster HP using combatant ID as key (no Character row)
        await redisState.SeedCharacterLiveStateAsync(monsterId, profile.MaxHp, profile.Id);

        // Add monster to active encounter combatant list
        activeEncounter.Combatants.Add(new CombatantRef(monsterId, gmUserId, "monster", isAiControlled));
        await redisState.SetActiveEncounterAsync(sessionId, activeEncounter);

        // Hidden from the party (3C.3): only in a fogged encounter, where players see only what they're sent.
        bool spawnsHidden = hidden && activeEncounter.FogOfWar;
        if (spawnsHidden)
        {
            var hiddenIds = await redisState.GetHiddenAsync(activeEncounter.EncounterId);
            hiddenIds.Add(monsterId);
            await redisState.SetHiddenAsync(activeEncounter.EncounterId, hiddenIds);
        }

        logger.LogInformation("AddMonster: Redis updated — map, HP seeded, encounter combatants updated");

        var monsterDto = CombatantDtos.Planning(monster, profile.MaxHp, hidden: spawnsHidden);
        var spawnDto = new PositionDto(spawnPos.X, spawnPos.Y);

        logger.LogInformation("AddMonster: complete, returning MonsterAdded result");
        return new AddMonsterResult(gameSession.Id, activeEncounter.EncounterId, monsterDto, spawnDto);
    }

    public async Task EndEncounterAsync(Guid encounterId, string winningSide, int finalRoundNumber)
    {
        var encounter = await db.Encounters.FirstOrDefaultAsync(e => e.Id == encounterId)
            ?? throw new InvalidOperationException($"Encounter {encounterId} not found.");
        // Already ended (the GM abandoned it while the last round played back): nothing more to do. PR 4 makes this guard
        // atomic (SPRINT_H2_1 R2).
        if (encounter.Status == EncounterStatus.Ended)
        {
            logger.LogInformation("EndEncounter: encounter={EncounterId} had already ended", encounterId);
            return;
        }

        await MarkEndedAsync(encounter, winningSide, finalRoundNumber);

        logger.LogInformation("EndEncounter: encounter={EncounterId} ended after round {Round}, winner={WinningSide}",
            encounterId, finalRoundNumber, winningSide);
    }

    public async Task<AbandonEncounterResult> AbandonEncounterAsync(string joinCode, string userId)
    {
        var gameSession = await db.GameSessions.FirstOrDefaultAsync(s => s.JoinCode == joinCode)
            ?? throw new GameActionException("Invalid join code.", isActionRejected: true);

        var member = await db.CampaignMembers
            .FirstOrDefaultAsync(m => m.CampaignId == gameSession.CampaignId && m.UserId == userId);
        if (member is null || member.Role != CampaignRole.Gm)
            throw new GameActionException("Only the GM can end the encounter.", isActionRejected: true);

        // From Postgres, not Redis: an encounter whose live state was lost (a Redis restart) can still be ended.
        var encounter = await db.Encounters
            .FirstOrDefaultAsync(e => e.GameSessionId == gameSession.Id && e.Status == EncounterStatus.Active)
            ?? throw new GameActionException("There's no battle to end.", isActionRejected: true);

        // Nothing is written back to the characters: the battle didn't count (SPRINT_H2_1 P5).
        await MarkEndedAsync(encounter, EncounterOutcomes.Abandoned, encounter.RoundNumber);

        logger.LogInformation("AbandonEncounter: encounter={EncounterId} abandoned by the GM in round {Round}",
            encounter.Id, encounter.RoundNumber);
        return new AbandonEncounterResult(gameSession.Id, encounter.Id, encounter.RoundNumber);
    }

    /// <summary>Marks the encounter Ended with an <c>encounter_ended</c> event, then clears its live state in Redis (DB first).</summary>
    private async Task MarkEndedAsync(Encounter encounter, string winningSide, int finalRoundNumber)
    {
        var now = DateTimeOffset.UtcNow;
        encounter.Status = EncounterStatus.Ended;
        encounter.EndedAt = now;
        encounter.RoundNumber = finalRoundNumber;

        db.GameEvents.Add(new GameEvent
        {
            Id = Guid.NewGuid(),
            EncounterId = encounter.Id,
            OccurredAt = now,
            EventType = "encounter_ended",
            Payload = JsonSerializer.Serialize(
                new { winningSide, roundNumber = finalRoundNumber },
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }),
        });

        // DB before Redis, same as resolution persistence.
        await db.SaveChangesAsync();

        var encounterIdStr = encounter.Id.ToString();
        await redisState.ClearPlannedActionsAsync(encounterIdStr);
        await redisState.ClearLockedInAsync(encounterIdStr);
        await redisState.ClearIntelAsync(encounterIdStr);
        await redisState.SetHiddenAsync(encounterIdStr, []);
        await redisState.DeleteActiveEncounterAsync(encounter.GameSessionId.ToString());
    }
}
