using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Models;
using RpgGame.Domain.Entities;

namespace RpgGame.Api.Services;

/// <summary>A combatant (with its combat profile already set) and the HP it starts the encounter on.</summary>
/// <param name="Hidden">Starts the encounter Hidden from its enemies (3C.3, SPRINT_3C H2).</param>
internal sealed record CombatantStart(EncounterCombatant Combatant, int CurrentHp, bool Hidden = false);

/// <summary>
/// The shared second half of starting an encounter, once its rows are saved: write the Redis live
/// state (active encounter, map, HP) and build the EncounterStarted / PlanningPhaseStarted payloads.
/// Used by the GM flow (EncounterService) and Quick Battle.
/// </summary>
internal static class EncounterLaunch
{
    public static async Task<EncounterStartedResult> PublishAsync(
        IRedisGameState redisState,
        Guid sessionId,
        Encounter encounter,
        IReadOnlyList<CombatantStart> starts,
        MapEntry map,
        bool planningTimerEnabled,
        string? mapName = null,
        string? gmUserId = null,
        string? quickBattlePresetId = null,
        bool staminaRules = false)
    {
        var sessionIdStr = sessionId.ToString();
        var timerSeconds = planningTimerEnabled ? GameConstants.PlanningTimerSeconds : 0;

        var activeEncounterEntry = new ActiveEncounterEntry(
            encounter.Id.ToString(),
            "planning",
            1,
            DateTimeOffset.UtcNow.AddSeconds(timerSeconds),
            starts.Select(s => new CombatantRef(
                s.Combatant.Id.ToString(), s.Combatant.UserId, s.Combatant.CombatantType, s.Combatant.IsAiControlled)).ToList(),
            planningTimerEnabled,
            encounter.FogOfWar,
            gmUserId,
            encounter.FogOfWar ? encounter.IntelSharing : RpgGame.Domain.Entities.IntelSharingModes.Shared,
            quickBattlePresetId,
            staminaRules);

        await redisState.SetActiveEncounterAsync(sessionIdStr, activeEncounterEntry);
        await redisState.SetMapAsync(encounter.Id.ToString(), map);
        foreach (var s in starts)
            await redisState.SeedCharacterLiveStateAsync(
                EncounterStateLoader.HpKeyFor(s.Combatant), s.CurrentHp, s.Combatant.Profile?.ProfileId ?? "");
        var hidden = starts.Where(s => s.Hidden).Select(s => s.Combatant.Id.ToString()).ToList();
        if (hidden.Count > 0) await redisState.SetHiddenAsync(encounter.Id.ToString(), hidden); // 3C.3

        var combatantDtos = starts.Select(s => CombatantDtos.Combatant(s.Combatant, s.CurrentHp, s.Hidden)).ToList();

        var mapDto = MapDtoFor(map, mapName);

        var battleMap = map.ToBattleMap();
        var planningCombatantDtos = starts.Select(s => CombatantDtos.Planning(s.Combatant, s.CurrentHp,
            position: map.Positions.TryGetValue(s.Combatant.Id.ToString(), out var p) ? new RpgGame.Rules.GridPosition(p.X, p.Y) : null,
            map: battleMap, hidden: s.Hidden, config: activeEncounterEntry.Rules)).ToList();

        return new EncounterStartedResult(
            sessionId,
            new EncounterStartedPayload(encounter.Id.ToString(), combatantDtos, mapDto, encounter.FogOfWar, activeEncounterEntry.IntelSharing),
            new PlanningPhaseStartedPayload(1, timerSeconds, planningCombatantDtos, RulesWireMapping.ApCosts(activeEncounterEntry.CallOutAllowed, activeEncounterEntry.Rules),
                StaminaRules: StaminaMode.RulesDto(activeEncounterEntry.Rules)));
    }

    /// <summary>The wire map (SPRINT_3M M6): size, positions, the terrain snapshot, the terrain table, the heights by row
    /// (3M.4; null when flat), the ley points as authored and the aspect table (3M.5).</summary>
    public static MapDto MapDtoFor(MapEntry map, string? mapName) =>
        new(map.GridWidth,
            map.GridHeight,
            map.Positions.ToDictionary(kv => kv.Key, kv => new PositionDto(kv.Value.X, kv.Value.Y)),
            map.MapId,
            mapName,
            map.Terrain is { Count: > 0 } rows ? rows : RpgGame.Rules.BattleMap.Open(map.GridWidth, map.GridHeight).Terrain.ToList(),
            RpgGame.Rules.TerrainType.All.Select(t => new TerrainTypeDto(t.Code.ToString(), t.Name, t.MoveCost, t.BlocksMovement, t.BlocksSight)).ToList(),
            Heights: map.Heights is { Count: > 0 } heights ? heights.Select(row => row.Select(c => c - '0').ToList()).ToList() : null,
            LeyPoints: (map.LeyPoints ?? []).Select(RpgGame.Api.Maps.LeyPointFile.ToDto).ToList(),
            Aspects: RpgGame.Api.Maps.LeyPointFile.Aspects());
}
