namespace RpgGame.Domain.Entities;

/// <summary>
/// One resolved round's numbers for the battle report (H2.2b, SPRINT_H2_2B P1), written with the round's
/// <see cref="GameEvent"/>s. <see cref="Stats"/> is JSON owned by the Api (<c>StoredRoundStats</c>).
/// </summary>
public class EncounterRoundStats
{
    public Guid EncounterId { get; set; }
    public int RoundNumber { get; set; }
    public string Stats { get; set; } = string.Empty;
    public Encounter Encounter { get; set; } = null!;
}

/// <summary>
/// A finished battle's report (H2.2b, SPRINT_H2_2B P1): who won and every combatant's totals, written once with the
/// battle's result. What the battle was (map, preset, setup hash, dates) is on its <see cref="Encounter"/>.
/// </summary>
public class BattleReport
{
    public Guid EncounterId { get; set; }
    /// <summary><c>party</c>, <c>enemy</c>, <c>draw</c>, <c>retreat</c> or <c>abandoned</c>.</summary>
    public string WinningSide { get; set; } = "";
    /// <summary>Rounds that were resolved.</summary>
    public int Rounds { get; set; }
    /// <summary>The version of the stats' definitions (<c>StoredRoundStats.Version</c>).</summary>
    public int StatsVersion { get; set; }
    /// <summary>JSON owned by the Api (<c>StoredRoundStats</c>, summed over the rounds).</summary>
    public string Totals { get; set; } = string.Empty;
    public Encounter Encounter { get; set; } = null!;
}
