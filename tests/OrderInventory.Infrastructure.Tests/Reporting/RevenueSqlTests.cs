using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Customers;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Inventory;
using OrderInventory.Application.Orders;
using OrderInventory.Application.Reporting;
using OrderInventory.Application.Seeding;
using OrderInventory.Domain.Identity;
using OrderInventory.Domain.Inventory;
using OrderInventory.Domain.Orders;
using OrderInventory.Infrastructure.Persistence;
using OrderInventory.Infrastructure.Identity;
using OrderInventory.Infrastructure.Reporting;
using OrderInventory.Testing;

namespace OrderInventory.Infrastructure.Tests.Reporting;

public sealed class RevenueSqlTests:IAsyncLifetime
{
    private readonly SqlServerFixture sql=new();
    public async Task InitializeAsync(){await sql.InitializeAsync();await sql.SeedAsync();}
    public Task DisposeAsync()=>sql.DisposeAsync();
    public static RevenueSeedService Seed(OrderInventoryDbContext c)=>new(new EfOrderData(c),new EfCatalogData(c),new EfCustomerData(c),new EfInventoryWriter(c,new EfCatalogData(c)),new EfSeedHistoryStore(c),new EfUserStore(c));
    [Fact]
    public async Task Independent_literal_oracle_proves_timezone_status_snapshots_empty_and_months()
    {
        await using var c=sql.CreateContext();await Seed(c).SeedAsync();
        var admin=new Actor(await c.UserAccounts.Where(x=>x.Role==UserRole.Admin).Select(x=>x.Id).SingleAsync(),UserRole.Admin);
        var a=await c.Products.SingleAsync(x=>x.Sku=="REPORT-A");var b=await c.Products.SingleAsync(x=>x.Sku=="REPORT-B");
        // Simulate actual post-sale rename/reprice/delete without changing the report oracle.
        await new InventoryService(new EfCatalogData(c),new EfInventoryWriter(c,new EfCatalogData(c)),new EfInventoryData(c),TimeProvider.System).AdjustAsync(admin,new(a.Id,-12,"Fixture count"),default);
        var catalog=new CatalogService(new EfCatalogData(c),TimeProvider.System);
        await catalog.UpdateProductAsync(admin,a.Id,new(a.CategoryId,"Current name must not appear",999),default);await catalog.DeleteProductAsync(admin,a.Id,default);
        var service=new RevenueReadService(new SqlRevenueQuery(c));
        var query=new RevenueQuery(new(2026,1,31),new(2026,2,3));
        var daily=await service.RevenueAsync(admin,query,false,default);
        Assert.Equal(new decimal[]{70,150,0},daily.Items.Select(x=>x.Revenue));Assert.Equal(220,daily.TotalRevenue);Assert.Equal(2,daily.OrderCount);
        var monthly=await service.RevenueAsync(admin,query,true,default);Assert.Equal(new decimal[]{70,150},monthly.Items.Select(x=>x.Revenue));
        var boundary=await service.RevenueAsync(admin,new(new(2026,2,1),new(2026,2,2)),false,default);Assert.Equal(150,boundary.TotalRevenue);
        var exclusive=await service.RevenueAsync(admin,new(new(2026,1,31),new(2026,2,1)),false,default);Assert.Equal(70,exclusive.TotalRevenue);
        var top=await service.TopAsync(admin,new(query.FromDate,query.ToDate),default);
        Assert.Equal(new[]{a.Id,b.Id},top.Items.Select(x=>x.ProductId));Assert.Equal(new long[]{7,4},top.Items.Select(x=>x.Quantity));Assert.Equal(new decimal[]{120,100},top.Items.Select(x=>x.Revenue));Assert.Equal("Report A latest",top.Items[0].Name);
        var empty=await service.TopAsync(admin,new(new(2027,1,1),new(2027,1,2)),default);Assert.Empty(empty.Items);
        // Actual cached plan of the executed parameterized aggregate, no fabricated plan claim.
        await c.Database.OpenConnectionAsync();await using var command=c.Database.GetDbConnection().CreateCommand();
        command.CommandText="SELECT TOP(1) CONVERT(nvarchar(max),q.query_plan) FROM sys.dm_exec_cached_plans p CROSS APPLY sys.dm_exec_query_plan(p.plan_handle) q CROSS APPLY sys.dm_exec_sql_text(p.plan_handle) t WHERE t.dbid=DB_ID() AND t.text LIKE '%COUNT_BIG(*) AS OrderCount%' AND t.text NOT LIKE '%sys.dm_exec_cached_plans%';";
        var plan=(string?)await command.ExecuteScalarAsync();Assert.NotNull(plan);Assert.Contains("Aggregate",plan);Assert.Contains("IX_Orders_CompletedAt",plan);
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));Directory.CreateDirectory(Path.Combine(root,".local"));await File.WriteAllTextAsync(Path.Combine(root,".local/phase06-revenue-query-plan.sqlplan"),plan);
    }
    [Fact]
    public async Task Seed_marker_failure_rolls_back_entire_dataset_and_repeat_preserves_it()
    {
        await using(var failed=sql.CreateContext(new FailMarker()))await Assert.ThrowsAsync<IOException>(()=>Seed(failed).SeedAsync());
        await using(var verify=sql.CreateContext()){Assert.Equal(0,await verify.Orders.CountAsync());Assert.Equal(0,await verify.Products.CountAsync());Assert.Equal(0,await verify.InventoryMovements.CountAsync());Assert.Equal(0,await verify.SeedHistory.CountAsync(x=>x.SeedUnitKey=="revenue-demo"));}
        await using(var c=sql.CreateContext()){await Seed(c).SeedAsync();await Seed(c).SeedAsync();}
        await using var read=sql.CreateContext();Assert.Equal(4,await read.Orders.CountAsync());Assert.Equal(1,await read.SeedHistory.CountAsync(x=>x.SeedUnitKey=="revenue-demo"));Assert.Equal(9,await read.InventoryMovements.CountAsync());
    }
    [Fact]
    public async Task Top_ties_use_revenue_then_product_id_and_limit()
    {
        await using var c=sql.CreateContext();await Seed(c).SeedAsync();
        // Make the two eligible product totals tie in quantity by adding B3; revenue breaks the tie (175>120).
        var admin=new Actor(await c.UserAccounts.Where(x=>x.Role==UserRole.Admin).Select(x=>x.Id).SingleAsync(),UserRole.Admin);
        var b=await c.Products.SingleAsync(x=>x.Sku=="REPORT-B");var customer=await c.Customers.SingleAsync();
        var orders=new OrderService(new EfOrderData(c),new EfCustomerData(c),new EfCatalogData(c),new EfInventoryWriter(c,new EfCatalogData(c)),TimeProvider.System);
        var order=await orders.CreateAsync(admin,new(customer.Id,[new(b.Id,3)]),default);
        await using(var tx=await new EfOrderData(c).BeginTransactionAsync(default)){await new EfOrderData(c).TryCompleteAsync(order.Id,admin.UserId,new(2026,2,1,0,0,0,TimeSpan.Zero),default);await tx.CommitAsync(default);}
        var top=await new RevenueReadService(new SqlRevenueQuery(c)).TopAsync(admin,new(new(2026,1,31),new(2026,2,3),1),default);
        Assert.Equal(b.Id,Assert.Single(top.Items).ProductId);Assert.Equal(175,top.Items[0].Revenue);
    }
    [Fact]
    public async Task Exact_ties_use_product_id_and_limits_are_stable()
    {
        await using var c=sql.CreateContext();await Seed(c).SeedAsync();var actor=new Actor(await c.UserAccounts.Where(x=>x.Role==UserRole.Admin).Select(x=>x.Id).SingleAsync(),UserRole.Admin);
        var catalog=new CatalogService(new EfCatalogData(c),TimeProvider.System);var category=await c.Categories.SingleAsync();var customer=await c.Customers.SingleAsync();
        List<int> ids=[];
        foreach(var sku in new[]{"TIE-A","TIE-B"})
        {
            var product=await catalog.CreateProductAsync(actor,new(category.Id,sku,sku,10),default);ids.Add(product.Id);
            await new InventoryService(new EfCatalogData(c),new EfInventoryWriter(c,new EfCatalogData(c)),new EfInventoryData(c),TimeProvider.System).ReceiveAsync(actor,new(product.Id,1),default);
            var order=await new OrderService(new EfOrderData(c),new EfCustomerData(c),new EfCatalogData(c),new EfInventoryWriter(c,new EfCatalogData(c)),TimeProvider.System).CreateAsync(actor,new(customer.Id,[new(product.Id,1)]),default);
            await using var tx=await new EfOrderData(c).BeginTransactionAsync(default);await new EfOrderData(c).TryCompleteAsync(order.Id,actor.UserId,new(2027,1,1,0,0,0,TimeSpan.Zero),default);await tx.CommitAsync(default);
        }
        var service=new RevenueReadService(new SqlRevenueQuery(c));var top=await service.TopAsync(actor,new(new(2027,1,1),new(2027,1,2)),default);Assert.Equal(ids.Order(),top.Items.Select(x=>x.ProductId));Assert.All(top.Items,x=>Assert.Equal(10,x.Revenue));
        var first=await service.TopAsync(actor,new(new(2027,1,1),new(2027,1,2),1),default);Assert.Equal(ids.Min(),Assert.Single(first.Items).ProductId);
    }
    [Fact]
    public async Task Lost_seed_ack_and_repeat_preserve_user_edits()
    {
        await using(var c=sql.CreateContext(new LostAck()))await Assert.ThrowsAsync<IOException>(()=>Seed(c).SeedAsync());
        await using(var edit=sql.CreateContext()){var a=await edit.Products.SingleAsync(x=>x.Sku=="REPORT-A");a.Update(a.CategoryId,"User edit",777,null);await edit.SaveChangesAsync();}
        await using var verify=sql.CreateContext();await Seed(verify).SeedAsync();Assert.Equal(4,await verify.Orders.CountAsync());Assert.Equal(9,await verify.InventoryMovements.CountAsync());Assert.Equal(777,(await verify.Products.SingleAsync(x=>x.Sku=="REPORT-A")).UnitPrice);
    }
    private sealed class LostAck:DbTransactionInterceptor
    {
        public override Task TransactionCommittedAsync(System.Data.Common.DbTransaction transaction,TransactionEndEventData data,CancellationToken ct=default)=>throw new IOException("Injected lost acknowledgement");
    }
    [Fact]
    public async Task SQL_aggregates_exceed_per_order_money_and_int_quantity_without_truncation()
    {
        await using var c=sql.CreateContext();await Seed(c).SeedAsync();var actor=new Actor(await c.UserAccounts.Where(x=>x.Role==UserRole.Admin).Select(x=>x.Id).SingleAsync(),UserRole.Admin);
        var category=await c.Categories.SingleAsync();var customer=await c.Customers.SingleAsync();var catalog=new CatalogService(new EfCatalogData(c),TimeProvider.System);
        var money=await catalog.CreateProductAsync(actor,new(category.Id,"MONEY-LIMIT","Money",999999999999999999m),default);
        var quantity=await catalog.CreateProductAsync(actor,new(category.Id,"QUANTITY-LIMIT","Quantity",1),default);
        var inventory=new InventoryService(new EfCatalogData(c),new EfInventoryWriter(c,new EfCatalogData(c)),new EfInventoryData(c),TimeProvider.System);
        var orders=new OrderService(new EfOrderData(c),new EfCustomerData(c),new EfCatalogData(c),new EfInventoryWriter(c,new EfCatalogData(c)),TimeProvider.System);
        foreach(var (product,amount) in new[]{(money.Id,1),(money.Id,1),(quantity.Id,int.MaxValue),(quantity.Id,int.MaxValue)})
        {
            await inventory.ReceiveAsync(actor,new(product,amount),default);var order=await orders.CreateAsync(actor,new(customer.Id,[new(product,amount)]),default);
            await using var tx=await new EfOrderData(c).BeginTransactionAsync(default);await new EfOrderData(c).TryCompleteAsync(order.Id,actor.UserId,new(2027,1,1,0,0,0,TimeSpan.Zero),default);await tx.CommitAsync(default);
        }
        var service=new RevenueReadService(new SqlRevenueQuery(c));var report=await service.RevenueAsync(actor,new(new(2027,1,1),new(2027,1,2)),false,default);
        Assert.Equal(2000000004294967292m,report.TotalRevenue);Assert.Equal(4,report.OrderCount);
        var top=await service.TopAsync(actor,new(new(2027,1,1),new(2027,1,2)),default);Assert.Equal(4294967294L,top.Items[0].Quantity);Assert.Equal(quantity.Id,top.Items[0].ProductId);
    }
    private sealed class FailMarker:SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data,InterceptionResult<int> result,CancellationToken ct=default)
        {if(data.Context!.ChangeTracker.Entries<SeedHistory>().Any(x=>x.State==EntityState.Added&&x.Entity.SeedUnitKey=="revenue-demo"))throw new IOException("Injected marker failure");return new(result);}
    }
}
