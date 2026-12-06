using RpgGame.Api.Contracts.Hub;
using RpgGame.Rules;

namespace RpgGame.Api.Services;

public interface IResolutionService
{
    Task<ResolvedRound> ResolveRoundAsync(Guid encounterId);
}

/// <summary>A resolved round: the full payload, and each viewer's copy of it when the encounter is fogged (3C PR 2).</summary>
/// <param name="Payload">The full round: what the GM gets, and everyone when fog of war is off.</param>
/// <param name="Views">Builds a player's copy of a fogged round; null where no copies can be built (test doubles).</param>
public sealed record ResolvedRound(ResolutionPayload Payload, ResolutionViews? Views = null)
{
    /// <summary>The payload <paramref name="viewer"/> may see: the full one for the GM, else their redacted copy.</summary>
    public ResolutionPayload For(Viewer viewer) => Views?.For(viewer) ?? Payload;
}

/// <summary>
/// Per-viewer copies of a resolved round (3C PR 2, SPRINT_3C V7). Who saw whom (<see cref="RoundSightings"/>) is worked
/// out once, the first time a player's copy is asked for, and each copy is built from the round by the same mapping as the
/// full payload.
/// </summary>
public sealed class ResolutionViews
{
    private readonly ResolutionPayload _full;
    private readonly ResolutionPayloadBuilder _builder;
    private readonly EncounterState _start;
    private readonly Lazy<RoundSightings> _sightings;

    internal ResolutionViews(ResolutionPayload full, ResolutionPayloadBuilder builder, EncounterState start, RoundOutcome outcome,
        Lazy<RoundSightings>? sightings = null)
    {
        _full = full;
        _builder = builder;
        _start = start;
        _sightings = sightings ?? new Lazy<RoundSightings>(() => RoundSightings.Build(start, outcome));
    }

    /// <summary>The GM's (the full round) or a player's copy.</summary>
    public ResolutionPayload For(Viewer viewer) =>
        viewer.IsGm ? _full : _builder.Build(ResolutionViewFilter.For(viewer, _start, _sightings.Value));
}
