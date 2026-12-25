using RpgGame.Api.Models;
using RpgGame.Rules;

namespace RpgGame.Api.Services;

/// <summary>
/// Last known enemy positions (3C.2, SPRINT_3C S4): after each round of a fogged encounter, one viewer key's list is brought
/// up to date from who saw whom (<see cref="RoundSightings"/>) and the round's Call Outs. Pure: lists in, list out.
/// </summary>
/// <remarks>
/// For each enemy, the latest thing the key learned this round wins: the last moment one of its sources saw it, or an
/// ally's Call Out (in its tick's Effects phase, so after that tick's sightings; a sighting wins a tie). Then:
/// <list type="bullet">
/// <item>seen at the end of the round → no entry (it's on the board, not a ghost);</item>
/// <item>seen or reported earlier in the round → an entry where it was then (replacing an older one);</item>
/// <item>an older entry (not refreshed this round) goes when a source sees its cell at the end of the round (it's empty:
/// the enemy would be seen) or after <see cref="RulesConfig.IntelExpiryRounds"/> rounds;</item>
/// <item>an enemy last seen dead or escaping leaves no entry.</item>
/// </list>
/// An entry gathered this round can be targeted in the next planning phase (S5).
/// </remarks>
internal static class IntelTracker
{
    public const string Seen = "seen";
    public const string Reported = "reported";

    /// <param name="existing">The key's entries before the round.</param>
    /// <param name="sourceIds">The combatants that see for the key (its viewer's sources).</param>
    /// <param name="start">The state the round started from (names, sides, combatant order).</param>
    /// <param name="round">The round just played.</param>
    public static List<IntelEntry> Update(
        IReadOnlyList<IntelEntry> existing,
        IReadOnlyList<string> sourceIds,
        EncounterState start,
        RoundOutcome outcome,
        RoundSightings sightings,
        int round)
    {
        var party = start.Combatants.Where(c => c.Team == "party").Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var sources = sourceIds.ToHashSet(StringComparer.Ordinal);
        var names = start.Combatants.ToDictionary(c => c.Id, c => c.Name);
        var old = existing.ToDictionary(e => e.CombatantId, StringComparer.Ordinal);

        // The latest news per enemy this round: (tick, order within the tick) and the entry it makes (null = seen dead or escaping).
        var latest = new Dictionary<string, ((int Tick, int Order) At, IntelEntry? Entry)>(StringComparer.Ordinal);
        void Offer(string id, (int, int) at, IntelEntry? entry)
        {
            if (!latest.TryGetValue(id, out var current) || at.CompareTo(current.At) > 0) latest[id] = (at, entry);
        }

        var enemies = start.Combatants.Where(c => !party.Contains(c.Id)).ToList();
        for (int t = 0; t < sightings.TickCount; t++)
        {
            int order = 0;
            foreach (var moment in sightings.MomentsOf(t))
            {
                order++;
                foreach (var enemy in enemies)
                {
                    if (!sightings.Seen(sources, enemy.Id, moment) || sightings.PositionAt(enemy.Id, moment) is not { } cell) continue;
                    Offer(enemy.Id, (t, order), sightings.StatusAt(enemy.Id, moment) == CombatantStatus.Dead ? null
                        : new IntelEntry(enemy.Id, enemy.Name, new Position(cell.X, cell.Y), round, t, Seen));
                }
            }
            // An enemy seen escaping, or called out as it went, is gone: no ghost (SPRINT_H2_2 E8).
            var escapes = outcome.Ticks[t].Escapes.Where(e => e.Success).Select(e => e.CombatantId).ToHashSet(StringComparer.Ordinal);
            foreach (var id in escapes.Where(id => sightings.Seen(sources, id, Moment.Attack(t))))
                Offer(id, (t, int.MaxValue), null);
            // Call Outs (Effects phase, after the tick's last moment): only an ally's, and only news to a key it doesn't see for.
            foreach (var call in outcome.Ticks[t].CallOuts)
            {
                if (!party.Contains(call.CallerId) || sources.Contains(call.CallerId)) continue;
                foreach (var r in call.Reported)
                    Offer(r.CombatantId, (t, int.MaxValue), escapes.Contains(r.CombatantId) ? null : new IntelEntry(r.CombatantId, names.GetValueOrDefault(r.CombatantId, "Unknown"),
                        new Position(r.Position.X, r.Position.Y), round, t, Reported, names.GetValueOrDefault(call.CallerId)));
            }
        }

        var result = new List<IntelEntry>();
        foreach (var enemy in enemies)
        {
            if (sightings.Seen(sources, enemy.Id, Moment.EndOfRound)) continue;
            if (latest.TryGetValue(enemy.Id, out var news))
            {
                if (news.Entry is { } fresh) result.Add(fresh);
                continue;
            }
            if (!old.TryGetValue(enemy.Id, out var entry)) continue;
            if (round - entry.Round >= RulesConfig.IntelExpiryRounds) continue;
            if (sightings.SeesCell(sources, new GridPosition(entry.Cell.X, entry.Cell.Y), Moment.EndOfRound)) continue;
            result.Add(entry);
        }
        return result;
    }

    /// <summary>Whether an entry can be targeted in the planning phase of <paramref name="planningRound"/> (S5): gathered in the round just played.</summary>
    public static bool Targetable(IntelEntry entry, int planningRound) => entry.Round == planningRound - 1;
}
