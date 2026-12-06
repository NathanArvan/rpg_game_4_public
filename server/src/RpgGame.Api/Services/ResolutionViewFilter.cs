using RpgGame.Rules;

namespace RpgGame.Api.Services;

/// <summary>
/// What one player may know about a resolved round (3C PR 2, SPRINT_3C V6, V7): every ally at every moment, and an enemy
/// at the moments one of the player's own characters saw it (<see cref="RoundSightings"/>). The decisions only: the
/// <see cref="ResolutionPayloadBuilder"/> asks it while it maps the round, so a player's copy goes through the same code
/// as the GM's full one.
/// </summary>
internal sealed class ResolutionViewFilter
{
    private readonly RoundSightings _sightings;
    private readonly IReadOnlySet<string> _party;
    private readonly IReadOnlyList<string> _sources;
    private readonly Dictionary<(string Id, Moment Moment), bool> _seen = [];

    /// <param name="party">The viewer's allies (the party side): always visible (V1).</param>
    /// <param name="sources">The combatants whose eyes the viewer sees through (their own characters).</param>
    public ResolutionViewFilter(RoundSightings sightings, IReadOnlySet<string> party, IReadOnlyList<string> sources)
    {
        _sightings = sightings;
        _party = party;
        _sources = sources;
    }

    /// <summary>A party viewer's filter for a round that started from <paramref name="start"/>.</summary>
    public static ResolutionViewFilter For(Viewer viewer, EncounterState start, RoundSightings sightings) =>
        new(sightings, start.Combatants.Where(c => c.Team == "party").Select(c => c.Id).ToHashSet(StringComparer.Ordinal),
            viewer.SourceIds);

    public RoundSightings Sightings => _sightings;

    /// <summary>On the viewer's side: always known, its whole queue and its prepared reactions included.</summary>
    public bool IsAlly(string id) => _party.Contains(id);

    /// <summary>Whether the viewer knows where <paramref name="id"/> was at <paramref name="moment"/>: an ally, or an enemy seen then.</summary>
    public bool Knows(string? id, Moment moment)
    {
        if (id is null) return false;
        if (_party.Contains(id)) return true;
        if (_seen.TryGetValue((id, moment), out var seen)) return seen;
        return _seen[(id, moment)] = _sightings.Seen(_sources, id, moment);
    }

    /// <summary>Known at some moment of tick <paramref name="tick"/> (its start, a step or its Attack phase).</summary>
    public bool KnowsInTick(string id, int tick) =>
        tick < _sightings.TickCount && _sightings.MomentsOf(tick).Any(m => Knows(id, m));
}
