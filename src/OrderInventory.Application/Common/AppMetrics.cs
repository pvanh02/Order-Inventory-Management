using System.Diagnostics.Metrics;

namespace OrderInventory.Application.Common;

/// <summary>Business and coordination metrics, exported through OpenTelemetry when it is configured.</summary>
public static class AppMetrics
{
    public const string MeterName = "OrderInventory";
    private static readonly Meter Meter = new(MeterName);

    private static readonly Counter<long> CacheLookups = Meter.CreateCounter<long>("oi.cache.lookups", description: "Cache-aside lookups by scope and result");
    private static readonly Counter<long> OrderEvents = Meter.CreateCounter<long>("oi.orders.events", description: "Order lifecycle transitions and idempotent replays");
    private static readonly Counter<long> LoginThrottled = Meter.CreateCounter<long>("oi.auth.login_throttled", description: "Login attempts rejected by rate limits");
    private static readonly Counter<long> RedisDegraded = Meter.CreateCounter<long>("oi.redis.degraded", description: "Redis operations that failed and fell back");

    public static void CacheLookup(string scope, bool hit) =>
        CacheLookups.Add(1, new KeyValuePair<string, object?>("scope", scope), new KeyValuePair<string, object?>("result", hit ? "hit" : "miss"));
    public static void Order(string action) => OrderEvents.Add(1, new KeyValuePair<string, object?>("action", action));
    public static void Throttled(string limit) => LoginThrottled.Add(1, new KeyValuePair<string, object?>("limit", limit));
    public static void Degraded(string operation) => RedisDegraded.Add(1, new KeyValuePair<string, object?>("operation", operation));
}
