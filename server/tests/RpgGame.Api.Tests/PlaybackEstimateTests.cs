using System.Text.Json;
using RpgGame.Api.Contracts.Hub;
using RpgGame.Api.Services;

namespace RpgGame.Api.Tests;

public class PlaybackEstimateTests
{
    private static readonly PlaybackTiming T = PlaybackTiming.Default;

    [Fact]
    public void Timing_MatchesTheFixture()
    {
        // contracts/playback-timing.json is what the client's PLAYBACK_TIMING is pinned to as well.
        var path = Path.Combine(AppContext.BaseDirectory, "playback-timing.json");
        var file = JsonSerializer.Deserialize<PlaybackTiming>(File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(T, file);
    }

    [Fact]
    public void QuietRound_IsAnIdleBeatPerTickAndTheLastFeedBeat()
    {
        var payload = Payload(Tick(0), Tick(1));
        Assert.Equal(Ms(3 * T.IdleMs), PlaybackEstimate.For(payload));
    }

    [Fact]
    public void Walking_AddsThePausesCameraAndPathPreview_ThenEachStep()
    {
        // Four steps: 1200 / 4 = 300 ms a step (the cap).
        var payload = Payload(Tick(0, movements: [Walk("a", 4)]));
        Assert.Equal(Ms(T.FramePauseMs + T.CameraMs + T.PathPreviewMs + 4 * 300 + T.IdleMs), PlaybackEstimate.For(payload));
    }

    [Fact]
    public void Standing_Still_IsNotAWalk()
    {
        var payload = Payload(Tick(0, movements: [Walk("a", 0)]));
        Assert.Equal(Ms(2 * T.IdleMs), PlaybackEstimate.For(payload));
    }

    private static int Exchange => T.SpotlightLeadMs + T.AnnounceMs + T.ImpactMs + T.BetweenMs;

    [Fact]
    public void AttacksDefeatsAndEndOfRound_EachAddTheirBeat()
    {
        var kill = new AttackResult("a", "A", "b", "B", "melee_attack", true, 5, 0, true, false, "A hits B", null, null, "dead", false);
        var payload = Payload(Tick(0, attacks: [kill])) with
        {
            EndOfRound = [new BleedoutResultDto("c", "C", 1, false, "C is bleeding out")],
        };
        Assert.Equal(Ms(Exchange + T.DefeatMs + Exchange + T.IdleMs), PlaybackEstimate.For(payload));  // the bleedout card is an exchange
    }

    [Fact]
    public void EachExchange_PlaysOnItsOwn_AWastedOneWithAShortCardAndNoImpact()
    {
        var hit = new AttackResult("a", "A", "b", "B", "melee_attack", true, 3, 7, false, false, "A hits B", null, null, "standing", false);
        var miss = hit with { AttackerId = "c", Hit = false, Damage = 0, FeedText = "C misses B" };
        var wasted = hit with { AttackerId = "d", Hit = false, Wasted = true, WastedReason = "out_of_melee_reach", FeedText = "D can't reach" };
        var parry = new ReactionResult("b", "B", "a", "A", "prepared", "parry", "Parry", 0, null, "B parries");
        var payload = Payload(Tick(0, attacks: [hit, miss, wasted], reactions: [parry]));
        var wastedMs = T.SpotlightLeadMs + T.WastedMs + T.BetweenMs;
        Assert.Equal(Ms(3 * Exchange + wastedMs + T.IdleMs), PlaybackEstimate.For(payload));
    }

    [Fact]
    public void Escapes_AreExchanges_AFailedOneShort()
    {
        var payload = Payload(Tick(0) with
        {
            Escapes = [new EscapeResultDto("a", "A", null, "A escapes off the map"), new EscapeResultDto("b", "B", "fell", "B can't escape")],
        });
        Assert.Equal(Ms(Exchange + T.SpotlightLeadMs + T.WastedMs + T.BetweenMs + T.IdleMs), PlaybackEstimate.For(payload));
    }

    [Fact]
    public void AMultiTargetAbility_PlaysAsOneExchange_WastedOnlyIfEveryAttackWas()
    {
        var shot = new AttackResult("k", "K", "g", "G", "ranged_attack", true, 3, 7, false, false, "K shoots G", null, null, "standing", false)
            with { AbilityId = "twin_shot" };
        var other = shot with { TargetId = "o", TargetName = "O", Hit = false, Damage = 0, FeedText = "K misses O" };
        var plain = shot with { AttackerId = "b", AbilityId = null, FeedText = "B hits G" };
        var payload = Payload(Tick(0, attacks: [shot, plain, other]));
        Assert.Equal(Ms(2 * Exchange + T.IdleMs), PlaybackEstimate.For(payload));

        var wastedShot = shot with { Wasted = true, WastedReason = "out_of_range" };
        var allWasted = Payload(Tick(0, attacks: [wastedShot, wastedShot with { TargetId = "o" }]));
        Assert.Equal(Ms(T.SpotlightLeadMs + T.WastedMs + T.BetweenMs + T.IdleMs), PlaybackEstimate.For(allWasted));
    }

    [Fact]
    public void AReactionMidMove_PlaysAsAnExchangeWhileTheWalkWaits()
    {
        var reaction = new ReactionResult("r", "R", "a", "A", "opportunity", null, null, 1, null, "R strikes A");
        var payload = Payload(Tick(0, movements: [Walk("a", 2)], reactions: [reaction]));
        // Two steps of 300 ms (1200 / 2 = 600, capped), and the reaction's exchange.
        var movement = T.FramePauseMs + T.CameraMs + T.PathPreviewMs + 2 * 300;
        Assert.Equal(Ms(movement + Exchange + T.IdleMs), PlaybackEstimate.For(payload));
    }

    [Fact]
    public void EffectsAndEndOfRound_GetACardEach_OneAbilitysConditionsTogether()
    {
        ConditionResult Mark(string target, string result = "applied", string? wasted = null) =>
            new("k", "K", target, target.ToUpperInvariant(), "marked", "Marked", true, "mark", result, 1, wasted, "k marks");
        var stabilize = new EffectResult("s", "stabilize", "S stabilizes D", "d", null);
        var payload = Payload(Tick(0, conditions: [Mark("g"), Mark("h", "resisted"), Mark("x", "wasted", "missed")], effects: [stabilize])) with
        {
            Periodic =
            [
                new PeriodicResultDto("o", "O", "burning", "Burning", true, ["flame"], "damage", 3, 0, 7, "standing", false, "O burns"),
                new PeriodicResultDto("o", "O", "regenerating", "Regenerating", false, [], "heal", 1, 0, 8, "standing", false, "O heals"),
            ],
            ExpiredConditions = [new ExpiredConditionDto("g", "G", "marked", "Marked", "G is no longer Marked")],
        };
        // Stabilize + one card for Mark (g and h; the missed x adds none), then one periodic card for O, the expiries card.
        Assert.Equal(Ms(2 * Exchange + Exchange + T.ExpiryMs + T.IdleMs), PlaybackEstimate.For(payload));
    }

    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms) + PlaybackEstimate.Margin;

    private static ResolutionPayload Payload(params TickResult[] ticks) => new(ticks, 2, [], [], [], []);

    private static TickResult Tick(
        int index, IReadOnlyList<MovementResult>? movements = null, IReadOnlyList<AttackResult>? attacks = null,
        IReadOnlyList<ReactionResult>? reactions = null, IReadOnlyList<ConditionResult>? conditions = null,
        IReadOnlyList<EffectResult>? effects = null) =>
        new(index, movements ?? [], attacks ?? [], effects ?? [], Reactions: reactions, Conditions: conditions);

    /// <summary>A walk of <paramref name="steps"/> cells east from (0, 0).</summary>
    private static MovementResult Walk(string id, int steps)
    {
        var path = Enumerable.Range(0, steps + 1).Select(x => new PositionDto(x, 0)).ToList();
        return new MovementResult(id, id.ToUpperInvariant(), path, path[^1], false, null);
    }
}
