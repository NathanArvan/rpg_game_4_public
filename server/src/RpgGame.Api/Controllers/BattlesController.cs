using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RpgGame.Api.Contracts.Battles;
using RpgGame.Api.Maps;
using RpgGame.Api.Reports;
using RpgGame.Api.Services;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;

namespace RpgGame.Api.Controllers;

/// <summary>
/// Past battles and their reports (H2.2b, SPRINT_H2_2B P6–P7), for anyone who had a party character in the battle and the
/// campaign's GM. To everyone else, and while a battle is still being fought, it doesn't exist (404).
/// </summary>
[ApiController]
[Route("api/battles")]
[Authorize]
[Produces("application/json")]
public class BattlesController(AppDbContext db, ICurrentUserAccessor user, MapCatalog maps) : ControllerBase
{
    private const int PageSize = 20;

    /// <param name="page">From 1.</param>
    /// <param name="presetId">Only battles from this Quick Battle preset.</param>
    /// <param name="outcome">Only battles that ended this way: <c>party</c>, <c>enemy</c>, <c>draw</c>, <c>retreat</c> or <c>abandoned</c>.</param>
    [HttpGet]
    [ProducesResponseType(typeof(BattleListDto), 200, "application/json")]
    public async Task<ActionResult<BattleListDto>> GetMyBattles(int page = 1, string? presetId = null, string? outcome = null)
    {
        if (user.UserId is not { } userId) return Unauthorized();
        page = Math.Clamp(page, 1, 100_000);

        var query = Visible(userId);
        if (presetId is not null) query = query.Where(r => r.Encounter.PresetId == presetId);
        if (outcome is not null) query = query.Where(r => r.WinningSide == outcome);

        var total = await query.CountAsync();
        var rows = await query
            .OrderByDescending(r => r.Encounter.EndedAt).ThenBy(r => r.EncounterId)
            .Skip((page - 1) * PageSize).Take(PageSize)
            .Select(r => new
            {
                r.EncounterId, r.Encounter.GameSession.Campaign.Name, r.Encounter.PresetId, r.Encounter.MapId, r.WinningSide, r.Rounds,
                r.Encounter.StartedAt, r.Encounter.EndedAt,
                Mine = r.Encounter.Combatants.Where(c => c.UserId == userId && c.CombatantType == "player")
                    .OrderBy(c => c.SortOrder).Select(c => c.CharacterName).ToList(),
            })
            .ToListAsync();

        return Ok(new BattleListDto(
            rows.Select(r => new BattleSummaryDto(r.EncounterId, r.Name, r.PresetId, r.MapId, maps.Find(r.MapId)?.Name, r.WinningSide,
                r.Rounds, r.EndedAt ?? r.StartedAt, r.Mine)).ToList(),
            total, page, PageSize));
    }

    [HttpGet("{encounterId:guid}")]
    [ProducesResponseType(typeof(BattleReportDto), 200, "application/json")]
    [ProducesResponseType(404)]
    public async Task<ActionResult<BattleReportDto>> GetBattle(Guid encounterId)
    {
        if (user.UserId is not { } userId) return Unauthorized();

        var report = await Visible(userId)
            .Include(r => r.Encounter).ThenInclude(e => e.GameSession).ThenInclude(s => s.Campaign)
            .Include(r => r.Encounter).ThenInclude(e => e.Combatants)
            .FirstOrDefaultAsync(r => r.EncounterId == encounterId);
        if (report is null) return NotFound();
        var encounter = report.Encounter;

        // Quick Battle's user is its campaign's GM on paper but fights as the party, so they see what a player sees.
        var isGm = encounter.PresetId is null && await db.CampaignMembers.AnyAsync(m =>
            m.CampaignId == encounter.GameSession.CampaignId && m.UserId == userId && m.Role == CampaignRole.Gm);

        var rounds = await db.EncounterRoundStats.AsNoTracking()
            .Where(r => r.EncounterId == encounterId && r.RoundNumber <= report.Rounds).OrderBy(r => r.RoundNumber).ToListAsync();
        var (combatants, details) = BattleReportView.For(
            encounter.Combatants.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).ToList(),
            StoredRoundStats.FromJson(report.Totals),
            rounds.Select(r => (r.RoundNumber, StoredRoundStats.FromJson(r.Stats))).ToList(),
            userId, isGm);

        return Ok(new BattleReportDto(encounterId, encounter.GameSession.Campaign.Name, encounter.PresetId, encounter.MapId,
            maps.Find(encounter.MapId)?.Name, encounter.FogOfWar, report.WinningSide, report.Rounds, encounter.StartedAt,
            encounter.EndedAt ?? encounter.StartedAt, combatants, details));
    }

    /// <summary>The reports this user may open. A report only exists once its battle is over.</summary>
    private IQueryable<BattleReport> Visible(string userId) => db.BattleReports.AsNoTracking().Where(r =>
        r.Encounter.Combatants.Any(c => c.UserId == userId && c.CombatantType == "player")
        || r.Encounter.GameSession.Campaign.Members.Any(m => m.UserId == userId && m.Role == CampaignRole.Gm));
}
