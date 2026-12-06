using System.Text.Json;
using OrderInventory.Application.Abstractions;

namespace OrderInventory.Application.Tests.Caching;

/// <summary>Dictionary-backed IAppCache that round-trips through JSON like the Redis adapter.</summary>
internal sealed class CacheFake : IAppCache
{
    private readonly Dictionary<string, string> items = [];
    private readonly Dictionary<string, long> versions = [];
    public int Hits { get; private set; }
    public Task<T?> GetAsync<T>(string key, CancellationToken ct) where T : class
    {
        if (!items.TryGetValue(key, out var json)) return Task.FromResult<T?>(null);
        Hits++;
        return Task.FromResult(JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web));
    }
    public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct) where T : class
    { items[key] = JsonSerializer.Serialize(value, JsonSerializerOptions.Web); return Task.CompletedTask; }
    public Task RemoveAsync(string key, CancellationToken ct) { items.Remove(key); return Task.CompletedTask; }
    public Task<long> GetVersionAsync(string scope, CancellationToken ct) => Task.FromResult(versions.GetValueOrDefault(scope));
    public Task BumpVersionAsync(string scope, CancellationToken ct) { versions[scope] = versions.GetValueOrDefault(scope) + 1; return Task.CompletedTask; }
}
