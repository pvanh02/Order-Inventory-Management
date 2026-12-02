namespace OrderInventory.Application.Reporting;

public sealed record RevenueQuery(DateOnly FromDate, DateOnly ToDate);
public sealed record TopProductsQuery(DateOnly FromDate, DateOnly ToDate, int TopN = 10);
public sealed record RevenueBucket(DateOnly Period, long OrderCount, decimal Revenue);
public sealed record TopProduct(int ProductId, string Sku, string Name, long Quantity, decimal Revenue);
public sealed record RevenueReport(DateOnly FromDate, DateOnly ToDate, string Granularity, string TimeZone, string Currency,
    string Recognition, decimal TotalRevenue, long OrderCount, IReadOnlyList<RevenueBucket> Items);
public sealed record TopProductsReport(DateOnly FromDate, DateOnly ToDate, int TopN, string TimeZone, string Currency,
    string Metric, IReadOnlyList<TopProduct> Items);
