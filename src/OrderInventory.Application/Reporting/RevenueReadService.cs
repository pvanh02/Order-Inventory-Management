using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;

namespace OrderInventory.Application.Reporting;

public sealed class RevenueReadService(IRevenueQuery data)
{
    public async Task<RevenueReport> RevenueAsync(Actor actor, RevenueQuery query, bool monthly, CancellationToken ct)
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
    public async Task<TopProductsReport> TopAsync(Actor actor, TopProductsQuery query, CancellationToken ct)
    {
        var (from, to) = RevenuePolicy.Range(actor, query.FromDate, query.ToDate);
        if (query.TopN is < 1 or > 100)
            throw new ValidationException(new Dictionary<string, string[]> { ["topN"] = ["Use 1..100, default 10."] });
        var rows = await data.TopAsync(from, to, query.TopN, ct);
        foreach (var row in rows) RevenuePolicy.Money(row.Revenue);
        return new(query.FromDate, query.ToDate, query.TopN, RevenuePolicy.Zone, "VND", "quantity DESC, revenue DESC, productId ASC", rows);
    }
}
