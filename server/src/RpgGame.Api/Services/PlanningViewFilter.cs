using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Models;
using RpgGame.Rules;

namespace RpgGame.Api.Services;

/// <summary>
/// What a viewer may know at the start of a round (3C, SPRINT_3C V8, V9): every ally, plus the enemies their characters
/// see (<see cref="Vision.SeenBy"/>). Pure: payloads in, the viewer's copy out. The GM's copy is the full payload.
/// </summary>
internal static class PlanningViewFilter
{
    /// <summary>
    /// The combatant ids <paramref name="viewer"/> knows about in <paramref name="state"/> (party = team "party"), or null
    /// for everything (the GM).
    /// </summary>
    public static IReadOnlySet<string>? KnownIds(EncounterState state, Viewer viewer)
    {
        if (viewer.IsGm) return null;
        var known = state.Combatants.Where(c => c.Team == "party").Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        known.UnionWith(Vision.SeenBy(state, viewer.SourceIds));
        return known;
    }

    public static EncounterStartedPayload ForViewer(EncounterStartedPayload payload, IReadOnlySet<string>? known) =>
        known is null
            ? payload
            : payload with
            {
                Combatants = payload.Combatants.Where(c => known.Contains(c.Id)).ToList(),
                Map = payload.Map with
                {
                    Positions = payload.Map.Positions.Where(kv => known.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value),
                },
            };

    public static PlanningPhaseStartedPayload ForViewer(PlanningPhaseStartedPayload payload, IReadOnlySet<string>? known) =>
        known is null ? payload : payload with { Combatants = payload.Combatants.Where(c => known.Contains(c.Id)).ToList() };

    /// <summary>
    /// A player's last known enemy positions for the planning phase of <paramref name="round"/> (3C.2, SPRINT_3C S4, S5):
    /// their stored entries, minus enemies they see now (those are on the board), each marked targetable if gathered in the
    /// round just played.
    /// </summary>
    public static List<IntelDto> Intel(IReadOnlyList<IntelEntry>? entries, IReadOnlySet<string>? known, int round) =>
        (entries ?? [])
            .Where(e => known is null || !known.Contains(e.CombatantId))
            .Select(e => new IntelDto(e.CombatantId, e.Name, new PositionDto(e.Cell.X, e.Cell.Y), e.Round, e.Tick, e.Source,
                e.ReporterName, IntelTracker.Targetable(e, round)))
            .ToList();

    /// <summary>The positions a planner may plan around (V9): only the combatants they know about.</summary>
    public static Dictionary<string, GridPosition> Positions(EncounterState state, IReadOnlySet<string>? known) =>
        state.Combatants
            .Where(c => c.Position is not null && (known is null || known.Contains(c.Id)))
            .ToDictionary(c => c.Id, c => c.Position!.Value);
}
