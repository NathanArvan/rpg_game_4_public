using System.Text.Json;
using System.Text.Json.Serialization;
using RpgGame.Rules;

namespace RpgGame.Api.Reports;

/// <summary>
/// The JSON of <c>EncounterRoundStats.Stats</c> and <c>BattleReport.Totals</c> (H2.2b, SPRINT_H2_2B P1): counters per
/// combatant, and which enemies the party saw.
/// </summary>
/// <param name="Combatants">By combatant id.</param>
/// <param name="SeenEnemies">In a fogged battle, the enemies any party character saw at some moment (P7); null with fog off.</param>
public sealed record StoredRoundStats(Dictionary<string, CombatantStats> Combatants, IReadOnlyList<string>? SeenEnemies)
{
    /// <summary>Raise it when a counter's meaning changes, so old and new battles aren't averaged together.</summary>
    public const int Version = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static StoredRoundStats FromJson(string json) =>
        JsonSerializer.Deserialize<StoredRoundStats>(json, Json) ?? throw new InvalidDataException("Empty battle stats.");

    /// <param name="sightings">Who saw whom this round, in a fogged battle; null with fog off.</param>
    public static StoredRoundStats Of(EncounterState start, RoundOutcome outcome, RoundSightings? sightings, RulesConfig? config = null) =>
        new(BattleStats.OfRound(start, outcome, config), sightings is null ? null : Seen(start, sightings));

    private static List<string> Seen(EncounterState start, RoundSightings sightings)
    {
        var party = start.Combatants.Where(c => c.Team == "party").Select(c => c.Id).ToList();
        var moments = Enumerable.Range(0, sightings.TickCount).SelectMany(sightings.MomentsOf).Append(Moment.EndOfRound).ToList();
        return start.Combatants
            .Where(c => c.Team != "party" && moments.Any(m => sightings.Seen(party, c.Id, m)))
            .Select(c => c.Id).ToList();
    }

    /// <summary>The battle's totals from its rounds, in order. A combatant added mid-fight starts with its first round.</summary>
    public static StoredRoundStats Sum(IReadOnlyList<StoredRoundStats> rounds) => new(
        rounds.SelectMany(r => r.Combatants.Keys).Distinct()
            .ToDictionary(id => id, id => CombatantStats.Sum(rounds.Where(r => r.Combatants.ContainsKey(id)).Select(r => r.Combatants[id]))),
        rounds.All(r => r.SeenEnemies is null) ? null : rounds.SelectMany(r => r.SeenEnemies ?? []).Distinct().ToList());
}
