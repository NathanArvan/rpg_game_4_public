namespace RpgGame.Rules;

/// <summary>When in a round something is checked for being seen (SPRINT_3C V6).</summary>
public enum MomentKind
{
    /// <summary>A movement step of a tick: step 0 is the start of the tick, step s is after every mover's s-th step.</summary>
    Step,
    /// <summary>A tick's Attack phase: positions after its movement, when attacks, heals and effects happen.</summary>
    Attack,
    /// <summary>The end of the round: final positions (periodic effects, bleedout, expiries, the next planning phase).</summary>
    EndOfRound,
}

/// <summary>A moment of a round at which sight is checked (SPRINT_3C V6).</summary>
/// <param name="Tick">0-based tick (ignored for <see cref="MomentKind.EndOfRound"/>).</param>
/// <param name="Step">For <see cref="MomentKind.Step"/>: 0 = the start of the tick, s = after the s-th lockstep step.</param>
public readonly record struct Moment(MomentKind Kind, int Tick = 0, int Step = 0)
{
    public static Moment TickStart(int tick) => new(MomentKind.Step, tick, 0);
    public static Moment AtStep(int tick, int step) => new(MomentKind.Step, tick, step);
    public static Moment Attack(int tick) => new(MomentKind.Attack, tick);
    public static readonly Moment EndOfRound = new(MomentKind.EndOfRound);

    public override string ToString() => Kind switch
    {
        MomentKind.Step when Step == 0 => $"t{Tick + 1} start",
        MomentKind.Step => $"t{Tick + 1} step {Step}",
        MomentKind.Attack => $"t{Tick + 1} attack",
        _ => "end of round",
    };
}

/// <summary>
/// Who saw whom during a round (SPRINT_3C V6): rebuilds every combatant's cell and status at every <see cref="Moment"/>
/// from the round's start state and its <see cref="RoundOutcome"/>, and answers <see cref="Seen"/> with
/// <see cref="Vision.Sees"/>. Pure, and it doesn't change the resolver: the per-viewer filters in the Api use it to decide
/// what each player is told.
/// </summary>
/// <remarks>
/// Paths are lockstep, so a mover's path index is its step: at step s it stands on <c>Path[min(s, last)]</c>. A mover backed
/// off a shared cell (SPRINT_3M B2) is placed on its reported path, which ends where it ended; that's also what playback
/// shows. Statuses change where the outcome reports them: reactions at their step, the tick's attacks, heals and stabilizes
/// from the start of the next tick, the end of round from <see cref="RoundOutcome.Next"/>. Downed and Stable sources see
/// only adjacent cells (<see cref="Vision.RangeOf"/>).
/// </remarks>
public sealed class RoundSightings
{
    private readonly BattleMap _map;
    private readonly Dictionary<string, CombatantState> _start;
    private readonly List<TickFrames> _ticks = [];
    private readonly Dictionary<string, Frame> _end;

    /// <summary>Everyone's cell, status and whether it's Hidden (3C.3) at one moment.</summary>
    private sealed record Frame(GridPosition? Position, CombatantStatus Status, bool Hidden = false);

    /// <summary>One tick's moments: the frames at each step (0 = the tick's start) and at its Attack phase.</summary>
    private sealed record TickFrames(List<Dictionary<string, Frame>> Steps, Dictionary<string, Frame> Attack);

    private RoundSightings(BattleMap map, Dictionary<string, CombatantState> start, Dictionary<string, Frame> end)
    {
        _map = map;
        _start = start;
        _end = end;
    }

    /// <summary>Rebuilds the round's moments from where it started and how it went.</summary>
    public static RoundSightings Build(EncounterState start, RoundOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(outcome);
        var combatants = start.Combatants.ToDictionary(c => c.Id);
        var end = outcome.Next.Combatants.ToDictionary(c => c.Id, c => new Frame(c.Position, c.Status, c.Hidden));
        var sightings = new RoundSightings(start.Map, combatants, end);

        var positions = start.Combatants.ToDictionary(c => c.Id, c => c.Position);
        var statuses = start.Combatants.ToDictionary(c => c.Id, c => c.Status);
        var hidden = start.Combatants.Where(c => c.Hidden && !c.IsDefeated).Select(c => c.Id).ToHashSet();
        Dictionary<string, Frame> Snapshot() =>
            positions.ToDictionary(kv => kv.Key, kv => new Frame(kv.Value, statuses[kv.Key], hidden.Contains(kv.Key)));
        void SetStatus(string id, CombatantStatus status)
        {
            statuses[id] = status;
            if (status != CombatantStatus.Standing) hidden.Remove(id); // a body is in plain sight
        }

        foreach (var tick in outcome.Ticks)
        {
            var reactions = tick.Reactions.Where(r => r.Step > 0 && r.Attack is not null).ToList();
            int steps = Math.Max(0, tick.Movements.Select(m => m.Path.Count - 1).DefaultIfEmpty(0).Max());
            steps = Math.Max(steps, reactions.Select(r => r.Step).DefaultIfEmpty(0).Max());

            var frames = new List<Dictionary<string, Frame>>(steps + 1) { Snapshot() };
            for (int s = 1; s <= steps; s++)
            {
                foreach (var m in tick.Movements)
                    if (m.Path.Count > 0) positions[m.CombatantId] = m.Path[Math.Min(s, m.Path.Count - 1)];
                foreach (var r in reactions.Where(r => r.Step == s))
                    SetStatus(r.Attack!.TargetId, r.Attack.TargetStatus);
                // A reaction from hiding reveals its reactor at that step (3C.3, SPRINT_3C H4).
                foreach (var r in tick.Revealed.Where(r => r.Step == s)) hidden.Remove(r.CombatantId);
                frames.Add(Snapshot());
            }
            foreach (var m in tick.Movements) positions[m.CombatantId] = m.FinalPosition;
            // Reveals in the Attack or Effects phase (an attack, a condition, an attack trigger) show at the Attack phase.
            foreach (var r in tick.Revealed.Where(r => r.Step == 0 || r.Step > steps)) hidden.Remove(r.CombatantId);
            sightings._ticks.Add(new TickFrames(frames, Snapshot()));

            // The Attack phase's falls and revivals, and stabilizes, count from the start of the next tick.
            foreach (var a in tick.Attacks.Where(a => !a.Wasted)) SetStatus(a.TargetId, a.TargetStatus);
            foreach (var h in tick.Heals.Where(h => !h.Wasted)) SetStatus(h.TargetId, h.TargetStatus);
            foreach (var e in tick.Effects.Where(e => e is { Type: EffectType.Stabilize, Wasted: false, TargetId: not null }))
                SetStatus(e.TargetId!, CombatantStatus.Stable);
            // Hiding (the Effects phase) and spotting (the end of the tick) count from the start of the next tick.
            foreach (var h in tick.Hides.Where(h => h.Success)) hidden.Add(h.CombatantId);
            foreach (var spot in tick.Spotted) hidden.Remove(spot.HiddenId);
            // Whoever escaped (SPRINT_H2_2 E4) is off the map from the start of the next tick.
            foreach (var e in tick.Escapes.Where(e => e.Success))
            {
                positions[e.CombatantId] = null;
                SetStatus(e.CombatantId, CombatantStatus.Escaped);
            }
        }
        return sightings;
    }

    /// <summary>The ticks the round had.</summary>
    public int TickCount => _ticks.Count;

    /// <summary>How many lockstep steps tick <paramref name="tick"/> had (0 when nobody moved).</summary>
    public int StepsIn(int tick) => _ticks[tick].Steps.Count - 1;

    /// <summary>Every moment of a tick, in order: its start, each step, its Attack phase.</summary>
    public IEnumerable<Moment> MomentsOf(int tick)
    {
        for (int s = 0; s <= StepsIn(tick); s++) yield return Moment.AtStep(tick, s);
        yield return Moment.Attack(tick);
    }

    /// <summary>Where <paramref name="combatantId"/> stood at <paramref name="moment"/>, or null (off the map, unknown id).</summary>
    public GridPosition? PositionAt(string combatantId, Moment moment) => FrameAt(combatantId, moment)?.Position;

    /// <summary><paramref name="combatantId"/>'s status at <paramref name="moment"/>.</summary>
    public CombatantStatus StatusAt(string combatantId, Moment moment) =>
        FrameAt(combatantId, moment)?.Status ?? CombatantStatus.Dead;

    /// <summary>
    /// Whether any of <paramref name="sourceIds"/> saw <paramref name="combatantId"/> at <paramref name="moment"/>, each
    /// from where it stood then with the sight its status gave it. A source sees itself; whether the two are enemies isn't
    /// checked here (allies are always visible to each other, SPRINT_3C V1, which the caller decides). A combatant Hidden at
    /// that moment (3C.3, SPRINT_3C H1) is seen only by itself and its allies.
    /// </summary>
    public bool Seen(IEnumerable<string> sourceIds, string combatantId, Moment moment)
    {
        if (FrameAt(combatantId, moment) is not { Position: { } cell } frame) return false;
        var sources = sourceIds as IReadOnlyCollection<string> ?? sourceIds.ToList();
        if (sources.Contains(combatantId)) return true;
        if (frame.Hidden)
            return sources.Any(s => _start.TryGetValue(s, out var source) && _start.TryGetValue(combatantId, out var target)
                                    && Relations.Between(source, target) == Relation.Ally)
                   && SeesCell(sources, cell, moment);
        return SeesCell(sources, cell, moment);
    }

    /// <summary>Whether <paramref name="combatantId"/> was Hidden from its enemies at <paramref name="moment"/> (3C.3).</summary>
    public bool HiddenAt(string combatantId, Moment moment) => FrameAt(combatantId, moment)?.Hidden ?? false;

    /// <summary>
    /// Whether any of <paramref name="sourceIds"/> saw the cell <paramref name="cell"/> at <paramref name="moment"/>, from where
    /// it stood then with the sight its status gave it (3C.2: a last known position seen empty is forgotten, SPRINT_3C S4).
    /// </summary>
    public bool SeesCell(IEnumerable<string> sourceIds, GridPosition cell, Moment moment)
    {
        foreach (var sourceId in sourceIds)
        {
            if (!_start.TryGetValue(sourceId, out var source) || FrameAt(sourceId, moment) is not { Position: { } from } frame) continue;
            if (frame.Status == CombatantStatus.Dead) continue;
            if (Vision.Sees(_map, from, Vision.RangeOf(source with { Status = frame.Status }), cell)) return true;
        }
        return false;
    }

    private Frame? FrameAt(string combatantId, Moment moment)
    {
        var frames = moment.Kind switch
        {
            MomentKind.EndOfRound => _end,
            _ when moment.Tick < 0 || moment.Tick >= _ticks.Count => null,
            MomentKind.Attack => _ticks[moment.Tick].Attack,
            _ => _ticks[moment.Tick].Steps[Math.Clamp(moment.Step, 0, _ticks[moment.Tick].Steps.Count - 1)],
        };
        return frames is not null && frames.TryGetValue(combatantId, out var f) ? f : null;
    }
}
