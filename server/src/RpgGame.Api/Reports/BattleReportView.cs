using RpgGame.Api.Contracts.Battles;
using RpgGame.Api.Services;
using RpgGame.Domain.Entities;
using RpgGame.Rules;

namespace RpgGame.Api.Reports;

/// <summary>
/// A saved battle as one viewer may see it (H2.2b, SPRINT_H2_2B P7). Pure. The GM sees everything; in a fogged battle a
/// player gets the enemies the party never saw as one row, without their number, names, HP or abilities.
/// </summary>
internal static class BattleReportView
{
    public const string UnseenId = "unseen";

    /// <param name="combatants">The encounter's combatants, in combatant order.</param>
    /// <param name="rounds">Its saved rounds, in order.</param>
    public static (List<BattleCombatantDto> Combatants, List<BattleRoundDto> Rounds) For(
        IReadOnlyList<EncounterCombatant> combatants, StoredRoundStats totals, IReadOnlyList<(int Number, StoredRoundStats Stats)> rounds,
        string userId, bool isGm)
    {
        // A combatant with no totals never took part (added after the last round).
        var fought = combatants.Where(c => totals.Combatants.ContainsKey(c.Id.ToString())).ToList();
        var unseen = isGm || totals.SeenEnemies is null
            ? []
            : fought.Where(c => !ViewerScope.IsParty(c.CombatantType) && !totals.SeenEnemies.Contains(c.Id.ToString()))
                .Select(c => c.Id.ToString()).ToHashSet();

        // Everyone who may open the report gets every party character's insights (I1). They're about the party's own numbers
        // only, so they give nothing away about the enemies.
        var party = fought.Where(c => ViewerScope.IsParty(c.CombatantType)).ToList();
        var rows = fought.Where(c => !unseen.Contains(c.Id.ToString()))
            .Select(c => Row(c, totals.Combatants[c.Id.ToString()], userId,
                party.Contains(c) ? BattleInsights.For(c, totals, party, rounds) : [])).ToList();
        if (unseen.Count > 0) rows.Add(UnseenRow(unseen.Select(id => totals.Combatants[id])));

        var details = rounds.Select(r =>
        {
            var seen = fought.Select(c => c.Id.ToString())
                .Where(id => !unseen.Contains(id) && r.Stats.Combatants.ContainsKey(id))
                .Select(id => RoundRow(id, [r.Stats.Combatants[id]]));
            var hidden = r.Stats.Combatants.Where(kv => unseen.Contains(kv.Key)).Select(kv => kv.Value).ToList();
            return new BattleRoundDto(r.Number, (hidden.Count == 0 ? seen : seen.Append(RoundRow(UnseenId, hidden))).ToList());
        }).ToList();
        return (rows, details);
    }

    private static BattleCombatantDto Row(EncounterCombatant c, CombatantStats stats, string userId, IReadOnlyList<BattleInsightDto> insights)
    {
        bool party = ViewerScope.IsParty(c.CombatantType);
        return new BattleCombatantDto(c.Id.ToString(), c.CharacterName, party ? "party" : "enemy", party && c.UserId == userId,
            Unseen: false, c.Profile?.ProfileId, c.Profile?.ProfileName, RulesWireMapping.ToWire(stats.EndStatus),
            stats.StartHp, stats.EndHp, stats.MaxHp, ToDto(stats, id => c.Profile?.Abilities?.FirstOrDefault(a => a.Id == id)?.Name), insights);
    }

    /// <summary>
    /// Only what the party felt or could work out: the attacks these enemies made and took. What they used, how they moved and
    /// how much AP they had would tell the party what's waiting for it.
    /// </summary>
    private static BattleCombatantDto UnseenRow(IEnumerable<CombatantStats> enemies)
    {
        var felt = new CombatantStats();
        foreach (var e in enemies)
            felt.Add(new CombatantStats
            {
                AttacksRolled = e.AttacksRolled, Hits = e.Hits, ExpectedHits = e.ExpectedHits, D20Counts = e.D20Counts,
                DamageDealt = e.DamageDealt, PeriodicDamage = e.PeriodicDamage, BiggestHit = e.BiggestHit, FallsCaused = e.FallsCaused,
                AttacksAgainst = e.AttacksAgainst, MissesAgainst = e.MissesAgainst, ExpectedHitsAgainst = e.ExpectedHitsAgainst,
                DamageTaken = e.DamageTaken,
            });
        return new BattleCombatantDto(UnseenId, "Unseen enemies", "enemy", IsMine: false, Unseen: true, null, null, null, null, null, null,
            ToDto(felt, _ => null), []);
    }

    private static BattleRoundCombatantDto RoundRow(string id, IReadOnlyList<CombatantStats> stats) => new(id,
        stats.Sum(s => s.DamageDealt), stats.Sum(s => s.DamageTaken),
        id == UnseenId ? 0 : stats.Sum(s => s.HealingDone), id == UnseenId ? 0 : stats.Sum(s => s.Falls));

    private static BattleStatsDto ToDto(CombatantStats s, Func<string, string?> abilityName) => new(
        s.AttacksRolled, s.Hits, Math.Round(s.ExpectedHits, 2),
        s.AttacksWasted.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key)
            .Select(kv => new WastedCountDto(RulesWireMapping.ToWire(kv.Key) ?? "", kv.Value)).ToList(),
        s.DamageDealt, s.Overkill, s.PeriodicDamage, s.DamageToAllies, s.BiggestHit, s.FallsCaused, s.FinishingBlows,
        s.AttacksRolled == 0 ? null : Math.Round(s.D20Counts.Select((n, i) => n * (i + 1)).Sum() / (double)s.AttacksRolled, 1),
        s.D20Counts,
        s.AttacksAgainst, s.MissesAgainst, Math.Round(s.ExpectedHitsAgainst, 2), s.DamageTaken, s.Falls,
        s.AttacksIntercepted, s.DamageIntercepted,
        s.HealingDone, s.Overheal, s.HealingReceived, s.Revives, s.Stabilizes, s.ConditionsApplied, s.ConditionsResisted,
        s.ApAvailable, s.ApSpent, s.ApWasted, s.ActionsBlocked, s.CellsMoved, s.RoundsStanding,
        s.OpportunityAttacksMade, s.OpportunityDamageDealt, s.OpportunityAttacksProvoked, s.OpportunityDamageTaken,
        s.ReactionsPrepared, s.ReactionsFired,
        s.Actions.OrderByDescending(kv => kv.Value.Damage + kv.Value.Healing).ThenBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new ActionStatsDto(kv.Key, ActionName(kv.Key, abilityName), kv.Value.Uses, kv.Value.Rolled, kv.Value.Hits,
                kv.Value.Wasted, kv.Value.Damage, kv.Value.Healing)).ToList(),
        s.Swings.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new SwingDto(kv.Key, kv.Value.HitsGained, kv.Value.HitsLost, kv.Value.HitsAvoided, kv.Value.HitsSuffered)).ToList());

    private static string ActionName(string id, Func<string, string?> abilityName) => id switch
    {
        BattleStats.Melee => "Melee attack",
        BattleStats.Ranged => "Ranged attack",
        BattleStats.Opportunity => "Opportunity attack",
        _ => abilityName(id) ?? id,
    };
}
