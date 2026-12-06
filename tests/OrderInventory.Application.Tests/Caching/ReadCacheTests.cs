using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Reporting;
using OrderInventory.Domain.Catalog;
using OrderInventory.Domain.Identity;

namespace OrderInventory.Application.Tests.Caching;

public sealed class ReadCacheTests
{
    private static readonly Actor Admin = new(1, UserRole.Admin);
    private static readonly DateTimeOffset Now = new(2026, 2, 10, 3, 0, 0, TimeSpan.Zero); // 10:00 on 2026-02-10 in UTC+7

    [Fact]
    public async Task Closed_report_range_is_served_from_cache_but_a_range_reaching_today_is_not()
    {
        var query = new Query(); var cache = new CacheFake();
        var service = new RevenueReadService(query, new Clock(Now), cache);
        var closed = new RevenueQuery(new(2026, 2, 1), new(2026, 2, 10));
        var first = await service.RevenueAsync(Admin, closed, false, default);
        var second = await service.RevenueAsync(Admin, closed, false, default);
        Assert.Equal(1, query.Calls);
        Assert.Equal(first.Items.Count, second.Items.Count);
        await service.RevenueAsync(Admin, new(new(2026, 2, 1), new(2026, 2, 11)), false, default);
        await service.RevenueAsync(Admin, new(new(2026, 2, 1), new(2026, 2, 11)), false, default);
        Assert.Equal(3, query.Calls);
        await service.TopAsync(Admin, new(new(2026, 2, 1), new(2026, 2, 10), 5), default);
        await service.TopAsync(Admin, new(new(2026, 2, 1), new(2026, 2, 10), 5), default);
        await service.TopAsync(Admin, new(new(2026, 2, 1), new(2026, 2, 10), 6), default);
        Assert.Equal(5, query.Calls);
    }

    [Fact]
    public async Task Staff_is_rejected_even_when_a_cached_report_exists_and_version_bump_invalidates()
    {
        var query = new Query(); var cache = new CacheFake();
        var service = new RevenueReadService(query, new Clock(Now), cache);
        var closed = new RevenueQuery(new(2026, 2, 1), new(2026, 2, 3));
        await service.RevenueAsync(Admin, closed, true, default);
        await Assert.ThrowsAsync<ForbiddenException>(() => service.RevenueAsync(new(2, UserRole.Staff), closed, true, default));
        await cache.BumpVersionAsync("reports", default);
        await service.RevenueAsync(Admin, closed, true, default);
        Assert.Equal(2, query.Calls);
    }

    [Fact]
    public async Task Category_list_is_cached_until_an_admin_change_bumps_the_version()
    {
        var data = new Catalog.CatalogFake(); var cache = new CacheFake();
        var service = new CatalogService(data, TimeProvider.System, cache);
        await service.ListCategoriesAsync(Admin, new() { Search = " drinks " }, default);
        await service.ListCategoriesAsync(new(2, UserRole.Staff), new() { Search = "drinks" }, default);
        Assert.Equal(1, data.CategoryListCalls);
        await service.CreateCategoryAsync(Admin, new("Snacks"), default);
        await service.ListCategoriesAsync(Admin, new() { Search = "drinks" }, default);
        Assert.Equal(2, data.CategoryListCalls);
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }

    private sealed class Query : IRevenueQuery
    {
        public int Calls;
        public Task<IReadOnlyList<RevenueBucket>> BucketsAsync(DateTimeOffset from, DateTimeOffset to, bool monthly, CancellationToken ct) { Calls++; return Task.FromResult<IReadOnlyList<RevenueBucket>>([]); }
        public Task<IReadOnlyList<TopProduct>> TopAsync(DateTimeOffset from, DateTimeOffset to, int topN, CancellationToken ct) { Calls++; return Task.FromResult<IReadOnlyList<TopProduct>>([]); }
    }

}
