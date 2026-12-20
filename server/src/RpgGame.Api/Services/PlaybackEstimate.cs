using RpgGame.Api.Contracts.Hub;

namespace RpgGame.Api.Services;

/// <summary>
/// How long a round's playback takes on the clients at normal speed, so the next planning phase (and its timer) waits it
/// out instead of eating into the players' planning time. Mirrors the beats the client's <c>buildTimeline</c>
/// (client/src/app/core/services/playback-timeline.ts) makes from a <see cref="ResolutionPayload"/>, beat kind by beat
/// kind, with the client's numbers (<see cref="PlaybackTiming"/>, pinned to contracts/playback-timing.json). Erring long
/// is fine: a client that is done early holds the next phase until it arrives; one that is still playing would lose
/// planning time.
/// </summary>
internal static class PlaybackEstimate
{
    /// <summary>Slack for the payload reaching the clients and their timers running late.</summary>
    internal static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(500);

    /// <summary>The playback length of a round, from its full (unfogged) payload, at speed 1.</summary>
    public static TimeSpan For(ResolutionPayload payload) => For(payload, PlaybackTiming.Default);

    public static TimeSpan For(ResolutionPayload payload, PlaybackTiming timing)
    {
        var ms = 0;
        foreach (var tick in payload.Ticks)
            ms += TickMs(tick, timing);

        if (payload.UnusedReactions is { Count: > 0 }) ms += timing.UnusedMs;
        if (payload.Periodic is { Count: > 0 } periodic)
        {
            ms += timing.PeriodicMs;
            if (periodic.Any(p => p.Fell)) ms += timing.DefeatMs;
        }
        if (payload.EndOfRound.Count > 0) ms += timing.BleedoutMs;
        if (payload.ExpiredConditions is { Count: > 0 }) ms += timing.ExpiryMs;
        ms += timing.IdleMs; // the feed's last lines may need a beat of their own

        return TimeSpan.FromMilliseconds(ms) + Margin;
    }

    private static int TickMs(TickResult tick, PlaybackTiming timing)
    {
        var ms = 0;
        var reactions = tick.Reactions ?? [];

        // Movement: pause, camera, path preview (when anyone walks), then one beat per lockstep step; a step a reaction
        // fired on is held longer.
        var steps = Math.Max(0, tick.Movements.Select(m => m.Path.Count - 1)
            .Concat(reactions.Select(r => r.Step))
            .Concat((tick.Sightings ?? []).SelectMany(s => s.Steps))
            .DefaultIfEmpty(0).Max());
        if (steps > 0 && tick.Movements.Any(m => m.Path.Count > 1))
            ms += timing.FramePauseMs + timing.CameraMs + timing.PathPreviewMs;
        if (steps > 0)
        {
            var stepMs = Math.Min(timing.MaxStepMs, Math.Max(timing.MinStepMs, timing.MoveTotalMs / steps));
            var reactionSteps = reactions.Where(r => r.Step > 0).Select(r => r.Step).Distinct().Count();
            ms += steps * stepMs + reactionSteps * Math.Max(0, timing.ReactionMs - stepMs);
        }

        // The exchanges, one at a time (attack triggers, attacks, heals, refused abilities): spotlight, card, impact, log;
        // a wasted one has a shorter card and no impact.
        var heals = tick.Heals ?? [];
        var uses = tick.AbilityUses ?? [];
        var movedByAbility = tick.Movements.Where(m => m.AbilityId is not null && m.Path.Count > 1)
            .Select(m => m.CombatantId).ToHashSet();
        var exchanges = tick.Attacks.Select(a => a.Wasted)
            .Concat(heals.Select(h => h.WastedReason is not null))
            .Concat(reactions.Where(r => r.Step == 0).Select(_ => false))
            .Concat(uses.Where(u => u.WastedReason is not null && !movedByAbility.Contains(u.CombatantId)).Select(_ => true));
        foreach (var wasted in exchanges)
            ms += timing.SpotlightLeadMs + timing.BetweenMs + (wasted ? timing.WastedMs : timing.AnnounceMs + timing.ImpactMs);
        // An ability with no attacks or heals of its own (a condition, Hide): its name floats over the user.
        if (uses.Any(u => u.WastedReason is null && !movedByAbility.Contains(u.CombatantId)
                && !tick.Attacks.Any(a => a.AttackerId == u.CombatantId && a.AbilityId == u.AbilityId)
                && !heals.Any(h => h.HealerId == u.CombatantId && h.AbilityId == u.AbilityId)))
            ms += timing.ImpactMs;
        if (tick.Attacks.Any(a => a.TargetDefeated)) ms += timing.DefeatMs;
        if (heals.Any(h => h.Revived && h.WastedReason is null)) ms += timing.ReviveMs;
        if (tick.Effects.Any(e => e.EffectType == "stabilize") || (tick.Conditions ?? []).Any(c => c.AbilityId is not null)
            || tick.CallOuts is { Count: > 0 } || tick.Hides is { Count: > 0 })
            ms += timing.EffectMs;
        if (tick.Spotted is { Count: > 0 }) ms += timing.SpottedMs;
        if (ms == 0) ms += timing.IdleMs; // a quiet tick still gets a beat

        return ms;
    }
}

/// <summary>The client's playback timing (PLAYBACK_TIMING), in ms; pinned to contracts/playback-timing.json by tests.</summary>
internal sealed record PlaybackTiming(
    int FramePauseMs, int CameraMs, int PathPreviewMs, int MoveTotalMs, int MinStepMs, int MaxStepMs,
    int SpotlightLeadMs, int AnnounceMs, int ImpactMs, int BetweenMs, int ReactionMs, int WastedMs, int IdleMs, int DefeatMs, int ReviveMs, int EffectMs, int SpottedMs, int PeriodicMs,
    int BleedoutMs, int ExpiryMs, int UnusedMs, int AuraMs, int FloatMs)
{
    public static readonly PlaybackTiming Default = new(
        FramePauseMs: 500, CameraMs: 600, PathPreviewMs: 700, MoveTotalMs: 1200, MinStepMs: 150, MaxStepMs: 300,
        SpotlightLeadMs: 450, AnnounceMs: 1400, ImpactMs: 650, BetweenMs: 500,
        ReactionMs: 1100, WastedMs: 900, IdleMs: 400, DefeatMs: 1000, ReviveMs: 900, EffectMs: 1200,
        SpottedMs: 1200, PeriodicMs: 1500, BleedoutMs: 1500, ExpiryMs: 900, UnusedMs: 700, AuraMs: 1000, FloatMs: 2500);
}
