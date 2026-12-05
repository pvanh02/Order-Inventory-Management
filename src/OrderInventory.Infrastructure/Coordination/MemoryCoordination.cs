using System.Collections.Concurrent;
using System.Text.Json;
using OrderInventory.Application.Abstractions;

namespace OrderInventory.Infrastructure.Coordination;

/// <summary>
/// In-process fallback used when no Redis connection is configured.
/// shortcut: state is per process, so rate limits and locks are not shared between API instances; configure Redis for more than one instance.
/// </summary>
public sealed class MemoryCoordination(TimeProvider clock) : IAppCache, IRequestLock, IAttemptCounter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ConcurrentDictionary<string, (string Value, DateTimeOffset? Expires)> _items = new();
    private readonly Lock _gate = new();

    private string? Read(string key)
    {
        if (!_items.TryGetValue(key, out var item)) return null;
        if (item.Expires is { } expires && expires <= clock.GetUtcNow()) { _items.TryRemove(key, out _); return null; }
        return item.Value;
    }
    private void Write(string key, string value, TimeSpan? ttl) => _items[key] = (value, ttl is { } t ? clock.GetUtcNow() + t : null);

    public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken) where T : class =>
        Task.FromResult(Read(key) is { } value ? JsonSerializer.Deserialize<T>(value, Json) : null);
    public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken cancellationToken) where T : class
    { Write(key, JsonSerializer.Serialize(value, Json), ttl); return Task.CompletedTask; }
    public Task RemoveAsync(string key, CancellationToken cancellationToken) { _items.TryRemove(key, out _); return Task.CompletedTask; }
    public Task<long> GetVersionAsync(string scope, CancellationToken cancellationToken) =>
        Task.FromResult(long.TryParse(Read("v:" + scope), out var v) ? v : 0);
    public Task BumpVersionAsync(string scope, CancellationToken cancellationToken) =>
        IncrementAsync("v:" + scope, TimeSpan.MaxValue, cancellationToken);

    public Task<bool> TryAcquireAsync(string key, TimeSpan ttl, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (Read(key) is not null) return Task.FromResult(false);
            Write(key, "1", ttl);
            return Task.FromResult(true);
        }
    }
    public Task ReleaseAsync(string key, CancellationToken cancellationToken) => RemoveAsync(key, cancellationToken);

    public Task<long> GetAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(long.TryParse(Read(key), out var v) ? v : 0);
    public Task<long> IncrementAsync(string key, TimeSpan window, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var exists = _items.TryGetValue(key, out var item) && Read(key) is not null;
            var next = (exists ? long.Parse(item.Value) : 0) + 1;
            _items[key] = (next.ToString(), exists ? item.Expires : window == TimeSpan.MaxValue ? null : clock.GetUtcNow() + window);
            return Task.FromResult(next);
        }
    }
    public Task<TimeSpan?> TimeToLiveAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(Read(key) is not null && _items.TryGetValue(key, out var item) && item.Expires is { } e ? e - clock.GetUtcNow() : (TimeSpan?)null);
    public Task ResetAsync(string key, CancellationToken cancellationToken) => RemoveAsync(key, cancellationToken);
}
