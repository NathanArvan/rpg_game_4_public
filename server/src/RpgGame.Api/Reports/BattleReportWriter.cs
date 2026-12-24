using Microsoft.EntityFrameworkCore;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;

namespace RpgGame.Api.Reports;

internal static class BattleReportWriter
{
    /// <summary>
    /// Adds the battle's report to <paramref name="db"/>, summed from its saved rounds; the caller saves it inside the
    /// transaction that ends the encounter (SPRINT_H2_2B P2). None for a battle with no resolved round, or one that was
    /// already under way when H2.2b was deployed (its first rounds were never counted).
    /// </summary>
    public static async Task AddAsync(AppDbContext db, Guid encounterId, string winningSide)
    {
        var rounds = await db.EncounterRoundStats.AsNoTracking()
            .Where(r => r.EncounterId == encounterId).OrderBy(r => r.RoundNumber).ToListAsync();
        if (rounds.Count == 0 || rounds[0].RoundNumber != 1) return;

        db.BattleReports.Add(new BattleReport
        {
            EncounterId = encounterId,
            WinningSide = winningSide,
            Rounds = rounds.Count,
            StatsVersion = StoredRoundStats.Version,
            Totals = StoredRoundStats.Sum(rounds.Select(r => StoredRoundStats.FromJson(r.Stats)).ToList()).ToJson(),
        });
    }
}
