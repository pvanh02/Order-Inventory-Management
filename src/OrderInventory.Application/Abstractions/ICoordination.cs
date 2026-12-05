namespace OrderInventory.Application.Abstractions;

// Coordination ports backed by Redis (or an in-process fallback). None of them is a source of truth:
// implementations treat a Redis failure as a cache miss, an acquired lock or a zero counter so SQL keeps
// correctness and the request still completes.

/// <summary>Cache-aside storage for read models that are safe to serve slightly stale or are immutable.</summary>
public interface IAppCache
{
    Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken) where T : class;
    Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken cancellationToken) where T : class;
    Task RemoveAsync(string key, CancellationToken cancellationToken);
    /// <summary>Current version of a key namespace; bumping it makes every key built from the old version unreachable.</summary>
    Task<long> GetVersionAsync(string scope, CancellationToken cancellationToken);
    Task BumpVersionAsync(string scope, CancellationToken cancellationToken);
}

/// <summary>Short-lived exclusive marker used to reject a duplicate request that is still running.</summary>
public interface IRequestLock
{
    Task<bool> TryAcquireAsync(string key, TimeSpan ttl, CancellationToken cancellationToken);
    Task ReleaseAsync(string key, CancellationToken cancellationToken);
}

/// <summary>Fixed-window counters for rate limiting.</summary>
public interface IAttemptCounter
{
    Task<long> GetAsync(string key, CancellationToken cancellationToken);
    /// <summary>Increments the counter; the window starts at the first increment.</summary>
    Task<long> IncrementAsync(string key, TimeSpan window, CancellationToken cancellationToken);
    Task<TimeSpan?> TimeToLiveAsync(string key, CancellationToken cancellationToken);
    Task ResetAsync(string key, CancellationToken cancellationToken);
}
