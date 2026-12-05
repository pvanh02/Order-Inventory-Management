using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Customers;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Inventory;
using OrderInventory.Application.Orders;
using OrderInventory.Application.Seeding;
using OrderInventory.Domain.Identity;
using OrderInventory.Domain.Inventory;
using OrderInventory.Infrastructure.Identity;
using OrderInventory.Infrastructure.Persistence;
using OrderInventory.Testing;

namespace OrderInventory.Infrastructure.Tests.Orders;

public sealed class OrderIntegrationTests : IAsyncLifetime
{
    private readonly SqlServerFixture sql = new();
    public async Task InitializeAsync() { await sql.InitializeAsync(); await sql.SeedAsync(); }
    public Task DisposeAsync() => sql.DisposeAsync();

    [Fact]
    public async Task Query_filters_count_page_ties_and_half_open_utc_interval_on_sql()
    {
        var s = await SampleAsync();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        await using var context = sql.CreateContext();
        var first = await Orders(context, new Clock(start)).CreateAsync(s.Admin, new(s.CustomerId, [new(s.ProductId, 1)]), default);
        var second = await Orders(context, new Clock(start)).CreateAsync(s.Staff, new(s.CustomerId, [new(s.ProductId, 1)]), default);
        var third = await Orders(context, new Clock(start.AddHours(1))).CreateAsync(s.Staff, new(s.OtherCustomerId, [new(s.ProductId, 2)]), default);
        var reads = Orders(context);
        var page = await reads.ListAsync(s.Staff, new() { Search = s.Sku, ProductId = s.ProductId, Status = "pending", MinTotal = 10, MaxTotal = 20, Sort = "total", Page = 2, PageSize = 1 }, default);
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(second.Id, Assert.Single(page.Items).Id);
        Assert.Equal(1, page.Items[0].LineCount);
        var customer = await reads.ListAsync(s.Staff, new() { CustomerId = s.CustomerId, Sort = "-total" }, default);
        Assert.Equal(new[] { first.Id, second.Id }, customer.Items.Select(item => item.Id));
        var actor = await reads.ListAsync(s.Admin, new() { CreatedBy = s.Staff.UserId, Sort = "-id" }, default);
        Assert.Equal(new[] { third.Id, second.Id }, actor.Items.Select(item => item.Id));
        var boundary = await reads.ListAsync(s.Admin, new() { From = start.ToOffset(TimeSpan.FromHours(7)), To = start.AddHours(1), Sort = "createdAt" }, default);
        Assert.Equal(new[] { first.Id, second.Id }, boundary.Items.Select(item => item.Id));
        var deep = await reads.ListAsync(s.Staff, new() { Page = int.MaxValue }, default);
        Assert.Equal(3, deep.TotalCount); Assert.Empty(deep.Items);
        Assert.Empty((await reads.ListAsync(s.Admin, new() { CustomerId = int.MaxValue }, default)).Items);
    }

    [Fact]
    public async Task Historical_list_search_and_detail_use_snapshots_after_reprice_and_soft_deletes()
    {
        var s = await SampleAsync();
        await using var context = sql.CreateContext();
        var order = await Orders(context).CreateAsync(s.Admin, new(s.CustomerId, [new(s.ProductId, 20)]), default);
        var catalog = new CatalogService(new EfCatalogData(context), TimeProvider.System);
        await catalog.UpdateProductAsync(s.Admin, s.ProductId, new(s.CategoryId, "Renamed after sale", 99), default);
        await catalog.DeleteProductAsync(s.Admin, s.ProductId, default);
        await new CustomerService(new EfCustomerData(context), TimeProvider.System).DeleteAsync(s.Admin, s.CustomerId, default);
        await using var verify = sql.CreateContext();
        var result = await Orders(verify).ListAsync(s.Staff, new() { Search = "Original snapshot", CustomerId = s.CustomerId, ProductId = s.ProductId }, default);
        Assert.Equal(order.Id, Assert.Single(result.Items).Id);
        Assert.Equal(200, result.Items[0].Total);
        Assert.Empty((await Orders(verify).ListAsync(s.Staff, new() { Search = "Renamed after sale" }, default)).Items);
        Assert.Equal("Original snapshot", (await Orders(verify).GetAsync(s.Staff, order.Id, default)).Lines[0].NameSnapshot);
    }

    [Fact]
    public async Task Concurrent_sale_receipt_adjustment_preserve_actual_movement_balance_chain()
    {
        var s = await SampleAsync();
        var gate = new BeforeProductLock(3);
        async Task Sale()
        {
            await using var context = sql.CreateContext(gate);
            await Orders(context).CreateAsync(s.Staff, new(s.CustomerId, [new(s.ProductId, 2)]), default);
        }
        async Task Receive()
        {
            await using var context = sql.CreateContext(gate);
            await Inventory(context).ReceiveAsync(s.Staff, new(s.ProductId, 3), default);
        }
        async Task Adjust()
        {
            await using var context = sql.CreateContext(gate);
            await Inventory(context).AdjustAsync(s.Admin, new(s.ProductId, -1, "Count correction"), default);
        }
        await Task.WhenAll(Sale(), Receive(), Adjust());
        await using var verify = sql.CreateContext();
        var movements = await verify.InventoryMovements.Where(item => item.ProductId == s.ProductId).OrderBy(item => item.Id).ToListAsync();
        var running = 0;
        foreach (var item in movements) { running += item.Delta; Assert.Equal(running, item.BalanceAfter); }
        Assert.Equal(4, movements.Count);
        Assert.Single(movements, item => item.Type == MovementType.Sale);
        Assert.Equal(20, running);
        Assert.Equal(running, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == s.ProductId)).OnHand);
    }

    [Fact]
    public async Task Seed_marker_failure_rolls_back_customer_audit_catalog_stock_order_and_history()
    {
        await using (var failing = sql.CreateContext(new FailMarker()))
            await Assert.ThrowsAsync<InjectedFailure>(() => Seed(failing).SeedAsync());
        await using var verify = sql.CreateContext();
        Assert.Equal(0, await verify.Customers.CountAsync()); Assert.Equal(0, await verify.CustomerAuditEntries.CountAsync());
        Assert.Equal(0, await verify.Categories.CountAsync()); Assert.Equal(0, await verify.Products.CountAsync());
        Assert.Equal(0, await verify.InventoryBalances.CountAsync()); Assert.Equal(0, await verify.InventoryMovements.CountAsync());
        Assert.Equal(0, await verify.Orders.CountAsync()); Assert.Equal(0, await verify.OrderLines.CountAsync());
        Assert.False(await verify.SeedHistory.AnyAsync(item => item.SeedUnitKey == OrderSeedService.SeedUnit));
        await Seed(verify).SeedAsync();
        await using var persisted = sql.CreateContext();
        Assert.Equal(1, await persisted.Orders.CountAsync());
        Assert.Equal(20000, (await persisted.Orders.SingleAsync()).Total);
        Assert.Equal(3, (await persisted.InventoryBalances.SingleAsync()).OnHand);
        Assert.Equal(2, await persisted.InventoryMovements.CountAsync());
        Assert.Equal(1, await persisted.CustomerAuditEntries.CountAsync());
    }

    [Theory]
    [InlineData("customer")]
    [InlineData("price")]
    public async Task Sale_races_customer_delete_or_reprice_under_the_same_row_locks(string race)
    {
        var s = await SampleAsync();
        var gate = new BeforeRowLock(race == "customer" ? "[Customers] WITH (UPDLOCK" : "[Products] WITH (UPDLOCK");
        OrderDto? order = null;
        async Task<Exception?> Buy()
        {
            await using var context = sql.CreateContext(gate);
            return await Record.ExceptionAsync(async () => { order = await Orders(context).CreateAsync(s.Staff, new(s.CustomerId, [new(s.ProductId, 1)]), default); });
        }
        async Task Change()
        {
            await using var context = sql.CreateContext(gate);
            if (race == "customer") await new CustomerService(new EfCustomerData(context), TimeProvider.System).DeleteAsync(s.Admin, s.CustomerId, default);
            else await new CatalogService(new EfCatalogData(context), TimeProvider.System).UpdateProductAsync(s.Admin, s.ProductId, new(s.CategoryId, "After", 15), default);
        }
        var buy = Buy();
        await Task.WhenAll(buy, Change());
        var error = await buy;
        await using var verify = sql.CreateContext();
        if (race == "customer" && error is not null)
        {
            Assert.IsType<OrderInventory.Application.Common.NotFoundException>(error);
            Assert.Equal(0, await verify.Orders.CountAsync());
            Assert.Equal(20, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == s.ProductId)).OnHand);
        }
        else
        {
            Assert.Null(error); Assert.NotNull(order);
            Assert.Equal(19, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == s.ProductId)).OnHand);
            Assert.Equal(1, await verify.InventoryMovements.CountAsync(item => item.Type == MovementType.Sale));
            var line = Assert.Single(order.Lines);
            Assert.True(line.UnitPriceSnapshot == 10 && line.NameSnapshot == "Original snapshot" || line.UnitPriceSnapshot == 15 && line.NameSnapshot == "After");
            Assert.Equal(line.UnitPriceSnapshot, order.Total);
        }
        if (race == "customer") Assert.True((await verify.Customers.SingleAsync(item => item.Id == s.CustomerId)).IsDeleted);
    }

    [Fact]
    public async Task Seed_lost_commit_ack_repeat_preserves_user_edits_and_never_resets_existing_catalog_stock()
    {
        await using (var context = sql.CreateContext())
        {
            var catalog = new EfCatalogData(context);
            await new CatalogSeedService(catalog, new EfInventoryWriter(context, catalog), new EfSeedHistoryStore(context), new EfUserStore(context), TimeProvider.System).SeedAsync();
        }
        await using (var lost = sql.CreateContext(new LostAck())) await Assert.ThrowsAsync<InjectedFailure>(() => Seed(lost).SeedAsync());
        int customerId;
        await using (var edit = sql.CreateContext())
        {
            var product = await edit.Products.SingleAsync(item => item.Sku == OrderSeedService.Sku);
            product.Update(product.CategoryId, "User edited demo", 12345, null);
            customerId = (await edit.Orders.SingleAsync()).CustomerId;
            var adminId = await edit.UserAccounts.Where(item => item.Role == UserRole.Admin).Select(item => item.Id).SingleAsync();
            await edit.SaveChangesAsync();
            await Inventory(edit).AdjustAsync(new(adminId, UserRole.Admin), new(product.Id, -1, "Count after seed"), default);
        }
        await using var verify = sql.CreateContext();
        await Seed(verify).SeedAsync();
        await Seed(verify).SeedAsync();
        Assert.Equal(1, await verify.Orders.CountAsync());
        Assert.Equal(1, await verify.SeedHistory.CountAsync(item => item.SeedUnitKey == OrderSeedService.SeedUnit));
        var demo = await verify.Products.SingleAsync(item => item.Sku == OrderSeedService.Sku);
        Assert.Equal("User edited demo", demo.Name);
        Assert.Equal(2, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == demo.Id)).OnHand);
        var coffeeId = await verify.Products.Where(item => item.Sku == "DEMO-COFFEE").Select(item => item.Id).SingleAsync();
        var teaId = await verify.Products.Where(item => item.Sku == "DEMO-TEA").Select(item => item.Id).SingleAsync();
        Assert.Equal(10, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == coffeeId)).OnHand);
        Assert.Equal(20, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == teaId)).OnHand);
        Assert.Equal(20000, (await Orders(verify).ListAsync(new(1, UserRole.Admin), new() { CustomerId = customerId }, default)).Items[0].Total);
    }

    [Fact]
    public async Task Seed_sku_conflict_cannot_create_partial_order_data()
    {
        var s = await SampleAsync();
        await using var context = sql.CreateContext();
        var catalog = new CatalogService(new EfCatalogData(context), TimeProvider.System);
        await catalog.CreateProductAsync(s.Admin, new(s.CategoryId, OrderSeedService.Sku, "Reserved by user", 42), default);
        var customers = await context.Customers.CountAsync();
        var products = await context.Products.CountAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Seed(context).SeedAsync());
        Assert.Equal(customers, await context.Customers.CountAsync());
        Assert.Equal(products, await context.Products.CountAsync());
        Assert.Equal(0, await context.Orders.CountAsync());
    }

    private async Task<Sample> SampleAsync()
    {
        await using var context = sql.CreateContext();
        var admin = new Actor(await context.UserAccounts.Where(item => item.Role == UserRole.Admin).Select(item => item.Id).SingleAsync(), UserRole.Admin);
        var staff = new Actor(await context.UserAccounts.Where(item => item.Role == UserRole.Staff).Select(item => item.Id).SingleAsync(), UserRole.Staff);
        var customers = new CustomerService(new EfCustomerData(context), TimeProvider.System);
        var first = await customers.CreateAsync(admin, new("First"), default);
        var second = await customers.CreateAsync(admin, new("Second"), default);
        var catalog = new CatalogService(new EfCatalogData(context), TimeProvider.System);
        var category = await catalog.CreateCategoryAsync(admin, new("List fixture"), default);
        var sku = Guid.NewGuid().ToString("N");
        var product = await catalog.CreateProductAsync(admin, new(category.Id, sku, "Original snapshot", 10), default);
        await Inventory(context).ReceiveAsync(admin, new(product.Id, 20), default);
        return new(admin, staff, first.Id, second.Id, category.Id, product.Id, sku);
    }
    private sealed record Sample(Actor Admin, Actor Staff, int CustomerId, int OtherCustomerId, int CategoryId, int ProductId, string Sku);
    private static OrderService Orders(OrderInventoryDbContext context, TimeProvider? clock = null) => new(new EfOrderData(context), new EfCustomerData(context), new EfCatalogData(context), new EfInventoryWriter(context, new EfCatalogData(context)), clock ?? TimeProvider.System);
    private static InventoryService Inventory(OrderInventoryDbContext context) => new(new EfCatalogData(context), new EfInventoryWriter(context, new EfCatalogData(context)), new EfInventoryData(context), TimeProvider.System);
    private static OrderSeedService Seed(OrderInventoryDbContext context) => new(new EfOrderData(context), new EfCatalogData(context), new EfCustomerData(context), new EfInventoryWriter(context, new EfCatalogData(context)), new EfSeedHistoryStore(context), new EfUserStore(context), Orders(context), TimeProvider.System);
    private sealed class Clock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
    private sealed class InjectedFailure : Exception;
    private sealed class FailMarker : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (data.Context!.ChangeTracker.Entries<SeedHistory>().Any(item => item.State == EntityState.Added && item.Entity.SeedUnitKey == OrderSeedService.SeedUnit)) throw new InjectedFailure();
            return new(result);
        }
    }
    private sealed class LostAck : DbTransactionInterceptor
    {
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData data, CancellationToken cancellationToken = default) => throw new InjectedFailure();
    }
    private sealed class BeforeProductLock(int participants) : DbCommandInterceptor
    {
        private int arrivals;
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData data, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("[Products] WITH (UPDLOCK", StringComparison.Ordinal) && Interlocked.Increment(ref arrivals) <= participants)
            { if (Volatile.Read(ref arrivals) == participants) ready.TrySetResult(); await ready.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken); }
            return result;
        }
    }
    private sealed class BeforeRowLock(string match) : DbCommandInterceptor
    {
        private int arrivals;
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData data, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains(match, StringComparison.Ordinal) && Interlocked.Increment(ref arrivals) <= 2)
            { if (Volatile.Read(ref arrivals) == 2) ready.TrySetResult(); await ready.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken); }
            return result;
        }
    }
}
