using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Models;
using RpgGame.Api.QuickBattle;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;

namespace RpgGame.Api.Services;

public class QuickBattleService(
    AppDbContext db,
    IRedisGameState redisState,
    BattlePresetCatalog presets,
    ILogger<QuickBattleService> logger) : IQuickBattleService
{
    public IReadOnlyList<QuickBattlePresetDto> ListPresets() =>
        presets.All.Select(p => new QuickBattlePresetDto(p.Id, p.Name, p.Description)).ToList();

    public async Task<QuickBattleStart> StartAsync(string userId, string presetId, bool staminaRules = false)
    {
        var preset = presets.Find(presetId)
            ?? throw new GameActionException($"Unknown battle preset '{presetId}'.", isActionRejected: true);

        var now = DateTimeOffset.UtcNow;
        var campaign = new Campaign { Id = Guid.NewGuid(), Name = $"Quick Battle — {preset.Name}", CreatedAt = now };
        var member = new CampaignMember { Id = Guid.NewGuid(), CampaignId = campaign.Id, UserId = userId, Role = CampaignRole.Gm };
        var session = new GameSession
        {
            Id = Guid.NewGuid(),
            CampaignId = campaign.Id,
            JoinCode = await JoinCodes.NewUniqueAsync(db),
            StartedAt = now,
        };

        // The caller owns every row: party combatants are theirs to plan, enemies are run by the AI.
        var placed = preset.Combatants.Select((p, i) => (Preset: p, Combatant: new EncounterCombatant
        {
            Id = Guid.NewGuid(),
            SortOrder = i, // the preset's order
            UserId = userId,
            CharacterId = null,
            CharacterName = p.Name,
            CombatantType = p.Side == BattlePresetCatalog.Party ? "player" : "monster",
            IsAiControlled = p.IsAiControlled,
            // Each row gets its own copy of the preset's values; stamina values only when the battle uses them.
            Profile = staminaRules ? p.Profile.Copy() : p.Profile.WithoutStamina(),
        })).ToList();

        var encounter = new Encounter
        {
            Id = Guid.NewGuid(),
            GameSessionId = session.Id,
            Status = EncounterStatus.Active,
            RoundNumber = 1,
            StartedAt = now,
            MapId = preset.MapId,
            FogOfWar = preset.FogOfWar,
            IntelSharing = preset.IntelSharing,
            PresetId = preset.Id,
            Combatants = placed.Select(x => x.Combatant).ToList(),
        };

        db.Campaigns.Add(campaign);
        db.CampaignMembers.Add(member);
        db.GameSessions.Add(session);
        db.Encounters.Add(encounter);
        await db.SaveChangesAsync();

        var map = new MapEntry(
            preset.GridWidth,
            preset.GridHeight,
            placed.ToDictionary(x => x.Combatant.Id.ToString(), x => new Position(x.Preset.X, x.Preset.Y)),
            new List<string>(),
            MapId: preset.MapId,
            Terrain: preset.MapId is null ? null : preset.Terrain?.ToList(),
            LeyPoints: preset.LeyPoints.Count == 0 ? null : preset.LeyPoints.Select(Maps.LeyPointFile.ToEntry).ToList(),
            Heights: preset.MapId is null ? null : preset.Heights?.ToList());

        var starts = placed.Select(x => new CombatantStart(x.Combatant, x.Preset.StartHp ?? x.Preset.Profile.MaxHp, x.Preset.Hidden)).ToList();
        var encounterResult = await EncounterLaunch.PublishAsync(
            redisState, session.Id, encounter, starts, map, planningTimerEnabled: false, mapName: preset.MapName,
            quickBattlePresetId: preset.Id, staminaRules: staminaRules);

        logger.LogInformation("QuickBattle: user={UserId} started preset={PresetId} staminaRules={StaminaRules} session={SessionId} encounter={EncounterId}",
            userId, preset.Id, staminaRules, session.Id, encounter.Id);

        return new QuickBattleStart(
            new QuickBattleStartedResult(session.JoinCode, campaign.Id, session.Id, preset.Id),
            encounterResult);
    }
}
