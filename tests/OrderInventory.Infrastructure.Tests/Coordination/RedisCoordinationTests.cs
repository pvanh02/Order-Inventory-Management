using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using OrderInventory.Infrastructure.Coordination;
using StackExchange.Redis;

namespace OrderInventory.Infrastructure.Tests.Coordination;

/// <summary>Runs against a real Redis (ConnectionStrings:Redis, default the Compose port 127.0.0.1:16379).</summary>
public sealed class RedisCoordinationTests : IAsyncLifetime
{
    private ConnectionMultiplexer redis = null!;
    private RedisCoordination coordination = null!;
    private readonly string prefix = $"test:{Guid.NewGuid():N}:";

    public async Task InitializeAsync()
    {
        var configured = new ConfigurationBuilder().AddUserSecrets("order-inventory-local").AddEnvironmentVariables().Build()
            .GetConnectionString("Redis") ?? "127.0.0.1:16379";
        redis = await ConnectionMultiplexer.ConnectAsync(configured);
        coordination = new(redis, new() { KeyPrefix = prefix }, NullLogger<RedisCoordination>.Instance);
    }

    public async Task DisposeAsync()
    {
        var server = redis.GetServers()[0];
        await foreach (var key in server.KeysAsync(pattern: prefix + "*")) await redis.GetDatabase().KeyDeleteAsync(key);
        await redis.DisposeAsync();
    }

    [Fact]
    public async Task Cache_round_trips_json_expires_and_version_bump_changes_scope()
    {
        await coordination.SetAsync("item", new Payload("a", 1), TimeSpan.FromMilliseconds(300), default);
        Assert.Equal(new Payload("a", 1), await coordination.GetAsync<Payload>("item", default));
        await Task.Delay(500);
        Assert.Null(await coordination.GetAsync<Payload>("item", default));
        Assert.Equal(0, await coordination.GetVersionAsync("scope", default));
        await coordination.BumpVersionAsync("scope", default);
        Assert.Equal(1, await coordination.GetVersionAsync("scope", default));
    }

    [Fact]
    public async Task Lock_is_exclusive_until_released()
    {
        Assert.True(await coordination.TryAcquireAsync("lock", TimeSpan.FromSeconds(5), default));
        Assert.False(await coordination.TryAcquireAsync("lock", TimeSpan.FromSeconds(5), default));
        await coordination.ReleaseAsync("lock", default);
        Assert.True(await coordination.TryAcquireAsync("lock", TimeSpan.FromSeconds(5), default));
    }

    [Fact]
    public async Task Counter_window_starts_on_first_hit_and_is_shared_by_parallel_callers()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => coordination.IncrementAsync("counter", TimeSpan.FromMinutes(1), default)));
        Assert.Equal(Enumerable.Range(1, 20).Select(i => (long)i), results.Order());
        var ttl = await coordination.TimeToLiveAsync("counter", default);
        Assert.InRange(ttl!.Value, TimeSpan.FromSeconds(50), TimeSpan.FromMinutes(1));
        await coordination.ResetAsync("counter", default);
        Assert.Equal(0, await coordination.GetAsync("counter", default));
    }

    [Fact]
    public async Task Unreachable_redis_degrades_to_miss_granted_lock_and_zero_count()
    {
        var options = ConfigurationOptions.Parse("127.0.0.1:1");
        options.AbortOnConnectFail = false; options.ConnectTimeout = 200; options.AsyncTimeout = 200;
        await using var down = await ConnectionMultiplexer.ConnectAsync(options);
        var degraded = new RedisCoordination(down, new(), NullLogger<RedisCoordination>.Instance);
        Assert.Null(await degraded.GetAsync<Payload>("x", default));
        Assert.True(await degraded.TryAcquireAsync("x", TimeSpan.FromSeconds(1), default));
        Assert.Equal(0, await degraded.IncrementAsync("x", TimeSpan.FromMinutes(1), default));
        await degraded.SetAsync("x", new Payload("b", 2), TimeSpan.FromSeconds(1), default);
    }

    private sealed record Payload(string Name, int Value);
}
