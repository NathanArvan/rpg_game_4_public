namespace RpgGame.Api.Services;

/// <summary>
/// How fast the server assumes clients play a round back (<see cref="RoundOrchestrator"/> waits
/// <see cref="PlaybackEstimate"/> ÷ <see cref="Speed"/> before the next phase). Normally 1. With
/// <c>Playback:Speed</c> set (a number from 1 to 20; env var <c>Playback__Speed</c>) the wait is that many times
/// shorter, so E2E tests, whose browsers play rounds back at the same speed (the client's
/// <c>rpg.playback.speedOverride</c>), don't sit through every animation. Like <see cref="DiceSetup"/>'s seed it's a
/// test setting: honoured only in the Development and E2E environments, and anywhere else the API refuses to start
/// rather than cut into real players' planning time.
/// </summary>
public sealed record PlaybackPacing(double Speed)
{
    public const string SpeedKey = "Playback:Speed";
    public const double MaxSpeed = 20;

    public static readonly PlaybackPacing Normal = new(1);

    public static PlaybackPacing Create(IConfiguration config, IHostEnvironment environment)
    {
        var raw = config[SpeedKey];
        if (string.IsNullOrWhiteSpace(raw))
            return Normal;

        if (!DiceSetup.SeedEnvironments.Any(environment.IsEnvironment))
            throw new InvalidOperationException(
                $"{SpeedKey} is set, but it is only allowed in {string.Join(" and ", DiceSetup.SeedEnvironments)} " +
                $"(this is {environment.EnvironmentName}). Remove the setting.");
        if (!double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var speed)
            || speed < 1 || speed > MaxSpeed)
            throw new InvalidOperationException($"{SpeedKey} must be a number from 1 to {MaxSpeed}, not '{raw}'.");
        return new PlaybackPacing(speed);
    }

    /// <summary>How long to wait out a round whose playback takes <paramref name="atSpeed1"/> at normal speed.</summary>
    public TimeSpan Wait(TimeSpan atSpeed1) => atSpeed1 / Speed;
}
