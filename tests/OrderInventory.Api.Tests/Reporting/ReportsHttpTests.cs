using System.Net;
using System.Net.Http.Json;
using OrderInventory.Api.Tests.Identity;
using OrderInventory.Application.Reporting;
using OrderInventory.Application.Seeding;
using OrderInventory.Infrastructure.Identity;
using OrderInventory.Infrastructure.Persistence;

namespace OrderInventory.Api.Tests.Reporting;

public sealed class ReportsHttpTests:ApiTestBase
{
    [Fact]
    public async Task Admin_reports_match_independent_seed_oracle_and_metadata()
    {
        await using(var c=Sql.CreateContext())await new RevenueSeedService(new EfOrderData(c),new EfCatalogData(c),new EfCustomerData(c),new EfInventoryWriter(c,new EfCatalogData(c)),new EfSeedHistoryStore(c),new EfUserStore(c)).SeedAsync();
        Authorize(await LoginAsync());const string range="?fromDate=2026-01-31&toDate=2026-02-03";
        using var daily=await Client.GetAsync("/api/v1/reports/revenue/daily"+range);Assert.Equal(HttpStatusCode.OK,daily.StatusCode);
        var days=(await daily.Content.ReadFromJsonAsync<RevenueReport>())!;Assert.Equal(220,days.TotalRevenue);Assert.Equal(new decimal[]{70,150,0},days.Items.Select(x=>x.Revenue));Assert.Equal("VND",days.Currency);Assert.Contains("UTC+07:00",days.TimeZone);Assert.Contains("CompletedAt",days.Recognition);
        using var monthly=await Client.GetAsync("/api/v1/reports/revenue/monthly"+range);Assert.Equal(HttpStatusCode.OK,monthly.StatusCode);Assert.Equal(new decimal[]{70,150},(await monthly.Content.ReadFromJsonAsync<RevenueReport>())!.Items.Select(x=>x.Revenue));
        using var top=await Client.GetAsync("/api/v1/reports/top-products"+range);Assert.Equal(HttpStatusCode.OK,top.StatusCode);var products=(await top.Content.ReadFromJsonAsync<TopProductsReport>())!;Assert.Equal(10,products.TopN);Assert.Equal(new long[]{7,4},products.Items.Select(x=>x.Quantity));Assert.Equal("Report A latest",products.Items[0].Name);
    }
    [Theory]
    [InlineData("revenue/daily")][InlineData("revenue/monthly")][InlineData("top-products")]
    public async Task Reports_require_Admin(string route)
    {
        using var anonymous=await Client.GetAsync("/api/v1/reports/"+route+"?fromDate=2026-01-01&toDate=2026-01-02");await ProblemAsync(anonymous,HttpStatusCode.Unauthorized);
        Authorize(await LoginAsync("Staff"));using var forbidden=await Client.GetAsync("/api/v1/reports/"+route+"?fromDate=2026-01-01&toDate=2026-01-02");await ProblemAsync(forbidden,HttpStatusCode.Forbidden);
    }
    [Theory]
    [InlineData("revenue/daily","")]
    [InlineData("revenue/daily","?fromDate=2026-02-01&toDate=2026-01-01")]
    [InlineData("revenue/monthly","?fromDate=2026-01-01&toDate=2028-01-01")]
    [InlineData("top-products","?fromDate=2026-01-01&toDate=2026-01-02&topN=101")]
    [InlineData("revenue/daily","?fromDate=not-a-date&toDate=2026-01-02")]
    public async Task Invalid_report_query_is_problem_400(string route,string query)
    {Authorize(await LoginAsync());using var invalid=await Client.GetAsync("/api/v1/reports/"+route+query);await ProblemAsync(invalid,HttpStatusCode.BadRequest);}
}
