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

        // End of round: unused reactions; a card per combatant for periodic effects (then anyone they drop) and for
        // bleedout; one card for the conditions that run out.
        if (payload.UnusedReactions is { Count: > 0 }) ms += timing.UnusedMs;
        if (payload.Periodic is { Count: > 0 } periodic)
        {
            ms += periodic.Select(p => p.CombatantId).Distinct().Count() * Exchange(timing, wasted: false);
            if (periodic.Any(p => p.Fell)) ms += timing.DefeatMs;
        }
        ms += payload.EndOfRound.Count * Exchange(timing, wasted: false);
        if (payload.ExpiredConditions is { Count: > 0 }) ms += timing.ExpiryMs;
        ms += timing.IdleMs; // the feed's last lines may need a beat of their own

        return TimeSpan.FromMilliseconds(ms) + Margin;
    }

    /// <summary>
    /// A tick's attacks as exchanges (true: wasted): one each, except that one ability use's attacks on several targets
    /// (Twin Shot, Cleave: the same attacker and ability) play as one exchange, wasted only if all of them were.
    /// </summary>
    private static IEnumerable<bool> AttackExchanges(IEnumerable<AttackResult> attacks) =>
        attacks.Select((a, i) => (a, key: a.AttackerId is not null && a.AbilityId is not null ? $"{a.AttackerId}|{a.AbilityId}" : $"#{i}"))
            .GroupBy(x => x.key)
            .Select(g => g.All(x => x.a.Wasted));

    /// <summary>One exchange: spotlight, card, impact, log; a wasted one has a shorter card and no impact.</summary>
    private static int Exchange(PlaybackTiming timing, bool wasted) =>
        timing.SpotlightLeadMs + timing.BetweenMs + (wasted ? timing.WastedMs : timing.AnnounceMs + timing.ImpactMs);

    private static int TickMs(TickResult tick, PlaybackTiming timing)
    {
        var ms = 0;
        var reactions = tick.Reactions ?? [];

        // Movement: pause, camera, path preview (when anyone walks), then one beat per lockstep step; each reaction at a
        // step plays as an exchange while the walk waits.
        var steps = Math.Max(0, tick.Movements.Select(m => m.Path.Count - 1)
            .Concat(reactions.Select(r => r.Step))
            .Concat((tick.Sightings ?? []).SelectMany(s => s.Steps))
            .DefaultIfEmpty(0).Max());
        if (steps > 0 && tick.Movements.Any(m => m.Path.Count > 1))
            ms += timing.FramePauseMs + timing.CameraMs + timing.PathPreviewMs;
        if (steps > 0)
            ms += steps * Math.Min(timing.MaxStepMs, Math.Max(timing.MinStepMs, timing.MoveTotalMs / steps));

        // The exchanges, one at a time: reactions mid-move, refused abilities, attack triggers, attacks, heals; then
        // stabilizes, each ability's conditions (one card per use; a missed one adds none), Call Outs, Hides, escapes, spots.
        var heals = tick.Heals ?? [];
        var uses = tick.AbilityUses ?? [];
        var conditions = (tick.Conditions ?? []).Where(c => c.AbilityId is not null).ToList();
        var hides = tick.Hides ?? [];
        var movedByAbility = tick.Movements.Where(m => m.AbilityId is not null && m.Path.Count > 1)
            .Select(m => m.CombatantId).ToHashSet();
        var exchanges = reactions.Where(r => r.Step > 0).Select(r => r.Attack?.Wasted ?? false)
            .Concat(uses.Where(u => u.WastedReason is not null && !movedByAbility.Contains(u.CombatantId)).Select(_ => true))
            .Concat(reactions.Where(r => r.Step == 0).Select(_ => false))
            .Concat(AttackExchanges(tick.Attacks))
            .Concat(heals.Select(h => h.WastedReason is not null))
            .Concat(tick.Effects.Where(e => e.EffectType == "stabilize").Select(e => e.WastedReason is not null))
            .Concat(conditions.Where(c => c.WastedReason != "missed").GroupBy(c => (c.SourceId, c.AbilityId))
                .Select(g => g.All(c => c.Result is not ("applied" or "refreshed" or "resisted"))))
            .Concat((tick.CallOuts ?? []).Select(_ => false))
            .Concat(hides.Select(_ => false))
            .Concat((tick.Escapes ?? []).Select(e => e.WastedReason is not null))
            .Concat((tick.Spotted ?? []).Select(_ => false));
        foreach (var wasted in exchanges)
            ms += Exchange(timing, wasted);

        // Stamina restored (Hold Fast) shows before the tick's movement, one beat for everyone who did.
        if (uses.Any(u => u.StaminaRestored is not null)) ms += timing.ImpactMs;

        // An ability with nothing else to show it (a condition-less, move-less one): its name floats over the user.
        if (uses.Any(u => u.WastedReason is null && u.StaminaRestored is null && !movedByAbility.Contains(u.CombatantId)
                && !tick.Attacks.Any(a => a.AttackerId == u.CombatantId && a.AbilityId == u.AbilityId)
                && !heals.Any(h => h.HealerId == u.CombatantId && h.AbilityId == u.AbilityId)
                && !conditions.Any(c => c.SourceId == u.CombatantId && c.AbilityId == u.AbilityId)
                && !hides.Any(h => h.CombatantId == u.CombatantId)))
            ms += timing.ImpactMs;
        if (tick.Attacks.Any(a => a.TargetDefeated)) ms += timing.DefeatMs;
        if (heals.Any(h => h.Revived && h.WastedReason is null)) ms += timing.ReviveMs;
        if (ms == 0) ms += timing.IdleMs; // a quiet tick still gets a beat

        return ms;
    }
}

/// <summary>The client's playback timing (PLAYBACK_TIMING), in ms; pinned to contracts/playback-timing.json by tests.</summary>
internal sealed record PlaybackTiming(
    int FramePauseMs, int CameraMs, int PathPreviewMs, int MoveTotalMs, int MinStepMs, int MaxStepMs,
    int SpotlightLeadMs, int AnnounceMs, int ImpactMs, int BetweenMs, int WastedMs, int IdleMs, int DefeatMs, int ReviveMs,
    int ExpiryMs, int UnusedMs, int AuraMs, int FloatMs)
{
    public static readonly PlaybackTiming Default = new(
        FramePauseMs: 500, CameraMs: 600, PathPreviewMs: 700, MoveTotalMs: 1200, MinStepMs: 150, MaxStepMs: 300,
        SpotlightLeadMs: 450, AnnounceMs: 1400, ImpactMs: 650, BetweenMs: 500,
        WastedMs: 900, IdleMs: 400, DefeatMs: 1000, ReviveMs: 900, ExpiryMs: 1400, UnusedMs: 700, AuraMs: 1000, FloatMs: 2500);
}
