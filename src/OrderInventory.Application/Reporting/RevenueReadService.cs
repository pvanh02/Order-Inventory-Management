using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;

namespace OrderInventory.Application.Reporting;

public sealed class RevenueReadService(IRevenueQuery data, TimeProvider? clock = null, IAppCache? cache = null)
{
    internal const string ReportScope = "reports";
    private static readonly TimeSpan ReportTtl = TimeSpan.FromHours(24);

    // A range that ended before today's Vietnam date can no longer change: completions are terminal and are
    // stamped with the server's current time, so only today's bucket keeps moving.
    private bool IsClosed(DateOnly toDate) =>
        clock is not null && toDate <= DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);

    private async Task<T> CachedAsync<T>(string name, DateOnly toDate, Func<Task<T>> load, CancellationToken ct) where T : class
    {
        if (cache is null || !IsClosed(toDate)) return await load();
        var key = $"reports:{await cache.GetVersionAsync(ReportScope, ct)}:{name}";
        var cached = await cache.GetAsync<T>(key, ct);
        AppMetrics.CacheLookup(ReportScope, cached is not null);
        if (cached is not null) return cached;
        var result = await load();
        await cache.SetAsync(key, result, ReportTtl, ct);
        return result;
    }

    public Task<RevenueReport> RevenueAsync(Actor actor, RevenueQuery query, bool monthly, CancellationToken ct)
    {
        RevenuePolicy.Range(actor, query.FromDate, query.ToDate); // authorize and validate before any cache read
        return CachedAsync($"revenue:{(monthly ? "month" : "day")}:{query.FromDate:yyyy-MM-dd}:{query.ToDate:yyyy-MM-dd}", query.ToDate,
            () => LoadRevenueAsync(actor, query, monthly, ct), ct);
    }

    public Task<TopProductsReport> TopAsync(Actor actor, TopProductsQuery query, CancellationToken ct)
    {
        RevenuePolicy.Range(actor, query.FromDate, query.ToDate);
        if (query.TopN is < 1 or > 100)
            throw new ValidationException(new Dictionary<string, string[]> { ["topN"] = ["Use 1..100, default 10."] });
        return CachedAsync($"top:{query.FromDate:yyyy-MM-dd}:{query.ToDate:yyyy-MM-dd}:{query.TopN}", query.ToDate,
            () => LoadTopAsync(actor, query, ct), ct);
    }

    private async Task<RevenueReport> LoadRevenueAsync(Actor actor, RevenueQuery query, bool monthly, CancellationToken ct)
    {
        var (from, to) = RevenuePolicy.Range(actor, query.FromDate, query.ToDate);
        var rows = await data.BucketsAsync(from, to, monthly, ct);
        var lookup = rows.ToDictionary(x => x.Period);
        List<RevenueBucket> items = [];
        var period = monthly ? new DateOnly(query.FromDate.Year, query.FromDate.Month, 1) : query.FromDate;
        decimal total = 0; long count = 0;
        while (period < query.ToDate)
        {
            var row = lookup.GetValueOrDefault(period) ?? new(period, 0, 0);
            RevenuePolicy.Money(row.Revenue);
            try { total = checked(total + row.Revenue); count = checked(count + row.OrderCount); }
            catch (OverflowException) { throw new ConflictException("report_overflow", "The report aggregate is too large."); }
            RevenuePolicy.Money(total); items.Add(row);
            period = monthly ? period.AddMonths(1) : period.AddDays(1);
        }
        return new(query.FromDate, query.ToDate, monthly ? "month" : "day", RevenuePolicy.Zone, "VND", "Completed / CompletedAt", total, count, items);
    }
    private async Task<TopProductsReport> LoadTopAsync(Actor actor, TopProductsQuery query, CancellationToken ct)
    {
        var (from, to) = RevenuePolicy.Range(actor, query.FromDate, query.ToDate);
        if (query.TopN is < 1 or > 100)
            throw new ValidationException(new Dictionary<string, string[]> { ["topN"] = ["Use 1..100, default 10."] });
        var rows = await data.TopAsync(from, to, query.TopN, ct);
        foreach (var row in rows) RevenuePolicy.Money(row.Revenue);
        return new(query.FromDate, query.ToDate, query.TopN, RevenuePolicy.Zone, "VND", "quantity DESC, revenue DESC, productId ASC", rows);
    }
}
