using System.Text.Json;
using Microsoft.Extensions.Logging;
using OrderInventory.Application.Abstractions;
using StackExchange.Redis;

namespace OrderInventory.Infrastructure.Coordination;

/// <summary>
/// Redis-backed coordination. Every call is guarded: on a Redis error it logs and degrades to the
/// behaviour that keeps SQL authoritative (miss, lock granted, counter zero, no-op write).
/// </summary>
public sealed class RedisCoordination(IConnectionMultiplexer redis, CoordinationOptions options, ILogger<RedisCoordination> logger)
    : IAppCache, IRequestLock, IAttemptCounter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private IDatabase Db => redis.GetDatabase();
    private string K(string key) => options.KeyPrefix + key;

    // Atomic INCR that starts the window on the first hit only.
    private const string IncrementScript = "local v = redis.call('INCR', KEYS[1]) if v == 1 then redis.call('PEXPIRE', KEYS[1], ARGV[1]) end return v";

    public async Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken) where T : class
    {
        var value = await Guard(() => Db.StringGetAsync(K(key)), RedisValue.Null, "cache get");
        return value.IsNullOrEmpty ? null : JsonSerializer.Deserialize<T>((string)value!, Json);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken cancellationToken) where T : class =>
        Guard(() => Db.StringSetAsync(K(key), JsonSerializer.Serialize(value, Json), ttl), false, "cache set");

    public Task RemoveAsync(string key, CancellationToken cancellationToken) =>
        Guard(() => Db.KeyDeleteAsync(K(key)), false, "cache remove");

    public async Task<long> GetVersionAsync(string scope, CancellationToken cancellationToken)
    {
        var value = await Guard(() => Db.StringGetAsync(K("v:" + scope)), RedisValue.Null, "version get");
        return value.TryParse(out long version) ? version : 0;
    }

    public Task BumpVersionAsync(string scope, CancellationToken cancellationToken) =>
        Guard(() => Db.StringIncrementAsync(K("v:" + scope)), 0L, "version bump");

    public Task<bool> TryAcquireAsync(string key, TimeSpan ttl, CancellationToken cancellationToken) =>
        Guard(() => Db.StringSetAsync(K(key), "1", ttl, When.NotExists), true, "lock acquire");

    public Task ReleaseAsync(string key, CancellationToken cancellationToken) =>
        Guard(() => Db.KeyDeleteAsync(K(key)), false, "lock release");

    public async Task<long> GetAsync(string key, CancellationToken cancellationToken)
    {
        var value = await Guard(() => Db.StringGetAsync(K(key)), RedisValue.Null, "counter get");
        return value.TryParse(out long count) ? count : 0;
    }

    public async Task<long> IncrementAsync(string key, TimeSpan window, CancellationToken cancellationToken)
    {
        var result = await Guard(() => Db.ScriptEvaluateAsync(IncrementScript, [K(key)], [(long)window.TotalMilliseconds]), RedisResult.Create(0), "counter increment");
        return (long)result;
    }

    public Task<TimeSpan?> TimeToLiveAsync(string key, CancellationToken cancellationToken) =>
        Guard(() => Db.KeyTimeToLiveAsync(K(key)), null, "counter ttl");

    public Task ResetAsync(string key, CancellationToken cancellationToken) =>
        Guard(() => Db.KeyDeleteAsync(K(key)), false, "counter reset");

    private async Task<T> Guard<T>(Func<Task<T>> operation, T fallback, string what)
    {
        try { return await operation(); }
        catch (Exception error) when (error is RedisException or TimeoutException or ObjectDisposedException)
        {
            OrderInventory.Application.Common.AppMetrics.Degraded(what);
            logger.LogWarning("Redis {Operation} failed ({FailureType}); continuing without Redis", what, error.GetType().Name);
            return fallback;
        }
    }
}
