using RpgGame.Api.Models;

namespace RpgGame.Api.Services;

/// <summary>
/// Someone watching an encounter (3C, SPRINT_3C V1): a user, not a character. The GM sees everything; a player sees what
/// their own characters (<see cref="SourceIds"/>) see, plus every ally.
/// </summary>
/// <param name="SourceIds">The combatants that give this viewer sight: the user's own party characters (none for the GM).</param>
internal sealed record Viewer(string UserId, bool IsGm, IReadOnlyList<string> SourceIds);

/// <summary>Who watches an encounter and through whose eyes (3C, SPRINT_3C V1, V11).</summary>
internal static class ViewerScope
{
    /// <summary>The party side: "player" combatants (teams come from the combatant type, like everywhere else).</summary>
    public static bool IsParty(string combatantType) => combatantType == "player";

    /// <summary>
    /// One SignalR group per user per session (SPRINT_3C V11). Every connection joins it next to <c>session:{id}</c>; the
    /// GM is addressed through theirs too (rather than a separate GM group), since who the GM is is decided per encounter
    /// (Quick Battle's user is the campaign's GM but a party viewer).
    /// </summary>
    public static string Group(Guid sessionId, string userId) => $"session:{sessionId}:user:{userId}";

    /// <summary>
    /// The viewers of an encounter: the GM (if it has one), and every other user who is connected to the session or controls
    /// a party character. A connected user with no character still gets the party's view of allies (but no enemies).
    /// </summary>
    public static IReadOnlyList<Viewer> ViewersOf(ActiveEncounterEntry encounter, IEnumerable<string> connectedUserIds)
    {
        var users = connectedUserIds
            .Concat(encounter.Combatants.Where(c => IsParty(c.CombatantType)).Select(c => c.UserId))
            .Where(u => !string.IsNullOrEmpty(u))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (encounter.GmUserId is { } gm && !users.Contains(gm)) users.Add(gm);

        return users.Select(u => ViewerFor(encounter, u)).ToList();
    }

    /// <summary>One user's viewer: the GM, or a player seeing through their own party characters.</summary>
    public static Viewer ViewerFor(ActiveEncounterEntry encounter, string userId) =>
        userId == encounter.GmUserId
            ? new Viewer(userId, IsGm: true, [])
            : new Viewer(userId, IsGm: false,
                encounter.Combatants.Where(c => c.UserId == userId && IsParty(c.CombatantType)).Select(c => c.Id).ToList());
}
