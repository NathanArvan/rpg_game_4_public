using Microsoft.EntityFrameworkCore;
using RpgGame.Domain.Entities;
using RpgGame.Infrastructure.Data;

namespace RpgGame.Api.Services;

/// <summary>
/// Which active encounter each character is fighting in (H2.1, SPRINT_H2_1 P5). A character is in at most one, so two
/// battles can never both write its result back.
/// </summary>
internal static class CharacterEncounters
{
    /// <summary>Character id → the active encounter it's a combatant in, for those of <paramref name="characterIds"/> that are.</summary>
    public static async Task<Dictionary<Guid, Guid>> ActiveAsync(AppDbContext db, IReadOnlyCollection<Guid> characterIds)
    {
        if (characterIds.Count == 0) return [];
        var rows = await db.EncounterCombatants
            .Where(c => c.CharacterId != null && characterIds.Contains(c.CharacterId.Value)
                        && c.Encounter.Status == EncounterStatus.Active)
            .Select(c => new { CharacterId = c.CharacterId!.Value, c.EncounterId })
            .ToListAsync();
        return rows.GroupBy(r => r.CharacterId).ToDictionary(g => g.Key, g => g.First().EncounterId);
    }

    public static async Task<Guid?> ActiveAsync(AppDbContext db, Guid characterId) =>
        (await ActiveAsync(db, [characterId])).TryGetValue(characterId, out var id) ? id : null;

    /// <summary>The refusal when a character is still fighting elsewhere (P5).</summary>
    public static string StillInBattle(string name) => $"{name} is still in a battle in another session.";
}
