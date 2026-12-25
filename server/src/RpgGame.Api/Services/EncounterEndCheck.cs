using RpgGame.Api.Contracts.Hub;

namespace RpgGame.Api.Services;

/// <summary>
/// Decides whether an encounter is over after a round. Sides come from CombatantType
/// ("player" → party, everything else → enemy) until combatants get an explicit side (3B.0 PR 3).
/// </summary>
internal static class EncounterEndCheck
{
    public const string Party = "party";
    public const string Enemy = "enemy";
    public const string Draw = "draw";
    public const string Retreat = "retreat";

    /// <returns>
    /// null if the encounter continues; otherwise the winning side, or <see cref="Draw"/> if both
    /// sides were wiped out. An encounter only ends if it has at least one combatant on each side,
    /// so a GM who started without monsters can still add one mid-encounter.
    /// An escaped combatant is gone, not beaten (SPRINT_H2_2 E6): a party with nobody left standing on the map of whom at least
    /// one escaped has retreated, unless the enemies are out too (then it left a won field). A draw needs everyone down.
    /// </returns>
    public static string? Evaluate(IReadOnlyList<PlanningCombatantDto> combatants)
    {
        var party = combatants.Where(c => c.CombatantType == "player").ToList();
        var enemies = combatants.Where(c => c.CombatantType != "player").ToList();

        if (party.Count == 0 || enemies.Count == 0) return null;

        var partyStanding = party.Any(c => !c.IsDefeated);
        var enemiesStanding = enemies.Any(c => !c.IsDefeated);

        return (partyStanding, enemiesStanding) switch
        {
            (true, true) => null,
            (true, false) => Party,
            (false, true) => party.Any(Escaped) ? Retreat : Enemy,
            (false, false) => combatants.Any(Escaped) ? Party : Draw,
        };
    }

    private static bool Escaped(PlanningCombatantDto c) => c.Status == RulesWireMapping.ToWire(RpgGame.Rules.CombatantStatus.Escaped);
}
