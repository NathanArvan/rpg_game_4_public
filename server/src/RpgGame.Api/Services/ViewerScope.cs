using RpgGame.Api.Models;
using RpgGame.Domain.Entities;

namespace RpgGame.Api.Services;

/// <summary>
/// Someone watching an encounter (3C, SPRINT_3C V1): a user, not a character. The GM sees everything; a player sees what
/// their own characters (<see cref="SourceIds"/>) see, plus every ally.
/// </summary>
/// <param name="SourceIds">The combatants that give this viewer sight (none for the GM): the user's own party characters, or
/// in a "shared" encounter every party character (3C.2, SPRINT_3C S1).</param>
/// <param name="IntelKey">Where this viewer's last known positions are kept in <c>encounter:{id}:intel</c> (3C.2, SPRINT_3C
/// S6): "party" when the party shares sight, else "user:{id}". Empty for the GM.</param>
public sealed record Viewer(string UserId, bool IsGm, IReadOnlyList<string> SourceIds, string IntelKey = "");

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

    /// <summary>The intel key the whole party shares when it shares sight (SPRINT_3C S6).</summary>
    public const string PartyIntelKey = "party";

    /// <summary>A player's own intel key in a "callout" encounter (SPRINT_3C S6).</summary>
    public static string UserIntelKey(string userId) => $"user:{userId}";

    /// <summary>Whether the party shares one picture (SPRINT_3C S1): every mode but "callout".</summary>
    public static bool SharesSight(ActiveEncounterEntry encounter) => encounter.IntelSharing != IntelSharingModes.CallOut;

    /// <summary>
    /// One user's viewer: the GM, or a player seeing through the party's eyes ("shared", SPRINT_3C S1) or their own
    /// characters' ("callout").
    /// </summary>
    public static Viewer ViewerFor(ActiveEncounterEntry encounter, string userId)
    {
        if (userId == encounter.GmUserId) return new Viewer(userId, IsGm: true, []);
        // Sharing sight is for the party's players: a connected user who controls no party character sees no enemies.
        bool shared = SharesSight(encounter)
            && encounter.Combatants.Any(c => IsParty(c.CombatantType) && c.UserId == userId);
        var sources = encounter.Combatants
            .Where(c => IsParty(c.CombatantType) && (shared || c.UserId == userId))
            .Select(c => c.Id).ToList();
        return new Viewer(userId, IsGm: false, sources, SharesSight(encounter) ? PartyIntelKey : UserIntelKey(userId));
    }

    /// <summary>
    /// Every intel list the encounter keeps (SPRINT_3C S6), with the sources that see for it: one for the party when it
    /// shares sight, else one per user who controls party characters.
    /// </summary>
    public static IReadOnlyList<(string Key, IReadOnlyList<string> SourceIds)> IntelKeys(ActiveEncounterEntry encounter)
    {
        var party = encounter.Combatants.Where(c => IsParty(c.CombatantType)).ToList();
        if (SharesSight(encounter)) return [(PartyIntelKey, party.Select(c => c.Id).ToList())];
        return party.GroupBy(c => c.UserId, StringComparer.Ordinal)
            .Select(g => (UserIntelKey(g.Key), (IReadOnlyList<string>)g.Select(c => c.Id).ToList()))
            .ToList();
    }
}
