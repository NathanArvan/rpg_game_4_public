using StackExchange.Redis;

namespace RpgGame.Api.IntegrationTests.Redis;

/// <summary>Claiming a round for resolution (H2.1, SPRINT_H2_1 R4): <c>encounter:{id}:claimed_rounds</c>.</summary>
[Collection(RedisCollection.Name)]
public class RedisRoundClaimTests(RedisFixture redis)
{
    private readonly IDatabase _db = redis.Db;

    [Fact]
    public async Task A_round_is_claimed_once_in_a_set_that_expires_in_an_hour()
    {
        var encounterId = RedisFixture.NewId();

        Assert.True(await redis.State.TryClaimRoundAsync(encounterId, 1));
        Assert.False(await redis.State.TryClaimRoundAsync(encounterId, 1));
        Assert.True(await redis.State.TryClaimRoundAsync(encounterId, 2)); // the next round is its own claim

        var key = $"encounter:{encounterId}:claimed_rounds";
        Assert.Equal(RedisType.Set, await _db.KeyTypeAsync(key));
        Assert.Equal(["1", "2"], (await _db.SetMembersAsync(key)).Select(v => v.ToString()).Order());
        var ttl = await _db.KeyTimeToLiveAsync(key);
        Assert.InRange(ttl!.Value, TimeSpan.FromMinutes(59), TimeSpan.FromHours(1));
    }

    [Fact]
    public async Task Racing_claims_of_one_round_have_exactly_one_winner()
    {
        var encounterId = RedisFixture.NewId();

        var claims = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => redis.State.TryClaimRoundAsync(encounterId, 3))));

        Assert.Single(claims, won => won);
    }

    [Fact]
    public async Task Clearing_removes_the_claims()
    {
        var encounterId = RedisFixture.NewId();
        await redis.State.TryClaimRoundAsync(encounterId, 1);

        await redis.State.ClearClaimedRoundsAsync(encounterId);

        Assert.False(await _db.KeyExistsAsync($"encounter:{encounterId}:claimed_rounds"));
        Assert.True(await redis.State.TryClaimRoundAsync(encounterId, 1));
    }
}
