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

    [Fact]
    public void AttacksDefeatsAndEndOfRound_EachAddTheirBeat()
    {
        var kill = new AttackResult("a", "A", "b", "B", "melee_attack", true, 5, 0, true, false, "A hits B", null, null, "dead", false);
        var payload = Payload(Tick(0, attacks: [kill])) with
        {
            EndOfRound = [new BleedoutResultDto("c", "C", 1, false, "C is bleeding out")],
        };
        Assert.Equal(Ms(T.AttackMs + T.DefeatMs + T.BleedoutMs + T.IdleMs), PlaybackEstimate.For(payload));
    }

    [Fact]
    public void AStepWithAReaction_IsHeldForIt()
    {
        var reaction = new ReactionResult("r", "R", "a", "A", "opportunity", null, null, 1, null, "R strikes A");
        var payload = Payload(Tick(0, movements: [Walk("a", 2)], reactions: [reaction]));
        // Two steps of 300 ms (1200 / 2 = 600, capped), the first held for the reaction.
        var movement = T.FramePauseMs + T.CameraMs + T.PathPreviewMs + 2 * 300 + (T.ReactionMs - 300);
        Assert.Equal(Ms(movement + T.IdleMs), PlaybackEstimate.For(payload));
    }

    private static TimeSpan Ms(int ms) => TimeSpan.FromMilliseconds(ms) + PlaybackEstimate.Margin;

    private static ResolutionPayload Payload(params TickResult[] ticks) => new(ticks, 2, [], [], [], []);

    private static TickResult Tick(
        int index, IReadOnlyList<MovementResult>? movements = null, IReadOnlyList<AttackResult>? attacks = null,
        IReadOnlyList<ReactionResult>? reactions = null) =>
        new(index, movements ?? [], attacks ?? [], [], Reactions: reactions);

    /// <summary>A walk of <paramref name="steps"/> cells east from (0, 0).</summary>
    private static MovementResult Walk(string id, int steps)
    {
        var path = Enumerable.Range(0, steps + 1).Select(x => new PositionDto(x, 0)).ToList();
        return new MovementResult(id, id.ToUpperInvariant(), path, path[^1], false, null);
    }
}
