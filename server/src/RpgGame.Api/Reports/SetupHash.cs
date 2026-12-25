using System.Security.Cryptography;
using System.Text.Json;
using RpgGame.Domain.Entities;
using RpgGame.Rules;

namespace RpgGame.Api.Reports;

/// <summary>
/// Identifies a battle's setup (H2.2b, SPRINT_H2_2B P5): the combatants' combat values, HP, places and controllers, the map
/// and the fog. Names and ids don't count. A retuned profile gives a new hash, so win rates never mix two versions of a fight.
/// </summary>
internal static class SetupHash
{
    /// <param name="start">The state round 1 started from.</param>
    /// <param name="staminaRules">Played with the stamina rules (SPRINT_STAMINA_PROTOTYPE P3): never the same fight as one without.</param>
    public static string Of(Encounter encounter, EncounterState start, bool staminaRules = false)
    {
        var states = start.Combatants.ToDictionary(c => c.Id);
        var setup = new
        {
            Combatants = encounter.Combatants.OrderBy(c => c.SortOrder).ThenBy(c => c.Id).Select(c => new
            {
                c.CombatantType,
                c.IsAiControlled,
                // Stamina values change nothing without their rules, so they don't change the hash either.
                Profile = staminaRules ? c.Profile : c.Profile?.WithoutStamina(),
                states[c.Id.ToString()].Hp,
                X = states[c.Id.ToString()].Position?.X,
                Y = states[c.Id.ToString()].Position?.Y,
                states[c.Id.ToString()].Hidden,
            }),
            start.Map.Terrain,
            start.Map.Heights,
            Ley = start.Map.LeySpecs,
            encounter.FogOfWar,
            encounter.IntelSharing,
        };
        byte[] json = [.. JsonSerializer.SerializeToUtf8Bytes(setup), .. staminaRules ? "stamina"u8 : default];
        return Convert.ToHexStringLower(SHA256.HashData(json))[..16];
    }
}
