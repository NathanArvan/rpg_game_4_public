using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using RpgGame.Api.Services;

namespace RpgGame.Api.Tests;

public class PlaybackPacingTests
{
    private static PlaybackPacing Create(string environment, string? speed)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(speed is null ? [] : [new KeyValuePair<string, string?>(PlaybackPacing.SpeedKey, speed)])
            .Build();
        return PlaybackPacing.Create(config, new Env(environment));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("E2E")]
    public void No_setting_means_normal_speed(string environment) =>
        Assert.Equal(1, Create(environment, null).Speed);

    [Theory]
    [InlineData("Development", "4", 4)]
    [InlineData("E2E", "2.5", 2.5)]
    public void A_speed_is_honoured_in_development_and_e2e(string environment, string raw, double expected) =>
        Assert.Equal(expected, Create(environment, raw).Speed);

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void A_speed_anywhere_else_stops_the_api(string environment)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Create(environment, "4"));
        Assert.Contains("only allowed in Development and E2E", ex.Message);
    }

    [Theory]
    [InlineData("fast")]
    [InlineData("0.5")]
    [InlineData("0")]
    [InlineData("21")]
    public void A_speed_that_isnt_from_1_to_20_stops_the_api(string raw) =>
        Assert.Throws<InvalidOperationException>(() => Create("E2E", raw));

    [Fact]
    public void The_wait_is_the_playback_divided_by_the_speed() =>
        Assert.Equal(TimeSpan.FromMilliseconds(2500), new PlaybackPacing(4).Wait(TimeSpan.FromSeconds(10)));

    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "RpgGame.Api";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
