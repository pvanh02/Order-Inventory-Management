using OrderInventory.Application.Reporting;

namespace OrderInventory.Application.Abstractions;

public interface IRevenueQuery
{
    Task<IReadOnlyList<RevenueBucket>> BucketsAsync(DateTimeOffset from, DateTimeOffset to, bool monthly, CancellationToken ct);
    Task<IReadOnlyList<TopProduct>> TopAsync(DateTimeOffset from, DateTimeOffset to, int topN, CancellationToken ct);
}
