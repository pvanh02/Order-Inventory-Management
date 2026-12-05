using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Common;
using OrderInventory.Application.Customers;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Inventory;
using OrderInventory.Application.Orders;
using OrderInventory.Domain.Identity;
using OrderInventory.Domain.Inventory;
using OrderInventory.Domain.Orders;
using OrderInventory.Infrastructure.Persistence;
using OrderInventory.Testing;

namespace OrderInventory.Infrastructure.Tests.Orders;

[Collection(SqlServerCollection.Name)]
public sealed class SqlOrderTests(SqlServerFixture sql)
{
    [Fact]
    public async Task Multi_line_order_merges_duplicates_and_persists_snapshots_stock_and_sale_sources()
    {
        var sample = await SetupAsync();
        await using var context = sql.CreateContext();
        var result = await Service(context).CreateAsync(sample.Actor, new(sample.CustomerId, [new(sample.First, 1), new(sample.First, 1), new(sample.Second, 1)]), default);
        Assert.Equal(70, result.Total);
        Assert.Equal("Pending", result.Status);
        Assert.Equal(2, result.Lines.Count);
        await using var verify = sql.CreateContext();
        Assert.Equal(0, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == sample.First)).OnHand);
        var history = await verify.InventoryMovements.Where(item => item.Type == MovementType.Sale && item.OrderLineId != null && result.Lines.Select(line => line.Id).Contains(item.OrderLineId.Value)).ToListAsync();
        Assert.Equal(2, history.Count);
        Assert.All(history, item => Assert.Equal(result.Lines.Single(line => line.Id == item.OrderLineId).ProductId, item.ProductId));
        Assert.Equal(-3, history.Sum(item => item.Delta));
        var read = await Service(verify).GetAsync(new(sample.Actor.UserId, UserRole.Staff), result.Id, default);
        Assert.Equal(result.Total, read.Total);
        Assert.Equal(result.CreatedBy, read.CreatedBy);
        var filtered = await new EfInventoryData(verify).MovementsAsync(new() { ProductId = sample.First, Type = "Sale" }, default);
        Assert.Equal("Sale", Assert.Single(filtered.Items).Type);
    }

    [Theory]
    [InlineData("shortage")]
    [InlineData("line")]
    [InlineData("movement")]
    public async Task Shortage_or_persistence_failure_rolls_back_all_order_stock_and_history(string fault)
    {
        var s = await SetupAsync();
        await using var before = sql.CreateContext();
        var count = await before.Orders.CountAsync();
        var lineCount = await before.OrderLines.CountAsync();
        var movementCount = await before.InventoryMovements.CountAsync();
        await using (var failing = sql.CreateContext(new FailSave(fault)))
        {
            var error = await Record.ExceptionAsync(() => Service(failing).CreateAsync(s.Actor, new(s.CustomerId,
                [new(s.First, 1), new(s.Second, fault == "shortage" ? 3 : 1)]), default));
            if (fault == "shortage") Assert.Equal("insufficient_stock", Assert.IsType<ConflictException>(error).Code);
            else Assert.IsType<InjectedFailure>(error);
        }
        await using var verify = sql.CreateContext();
        Assert.Equal(count, await verify.Orders.CountAsync());
        Assert.Equal(lineCount, await verify.OrderLines.CountAsync());
        Assert.Equal(movementCount, await verify.InventoryMovements.CountAsync());
        Assert.Equal(2, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == s.First)).OnHand);
        Assert.Equal(2, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == s.Second)).OnHand);
    }

    [Fact]
    public async Task Two_connections_buying_last_unit_have_exactly_one_committed_order()
    {
        var s = await SetupAsync();
        int otherCustomer;
        await using (var setup = sql.CreateContext())
        {
            otherCustomer = (await new CustomerService(new EfCustomerData(setup), TimeProvider.System).CreateAsync(s.Actor, new("Other"), default)).Id;
            await new InventoryService(new EfCatalogData(setup), new EfInventoryWriter(setup, new EfCatalogData(setup)), new EfInventoryData(setup), TimeProvider.System)
                .AdjustAsync(s.Actor, new(s.First, -1, "Last-unit fixture"), default);
        }
        var gate = new ProductGate();
        int ordersBefore;
        await using (var before = sql.CreateContext()) ordersBefore = await before.Orders.CountAsync();
        async Task<Exception?> Buy(int customerId)
        {
            await using var context = sql.CreateContext(gate);
            return await Record.ExceptionAsync(() => Service(context).CreateAsync(s.Actor, new(customerId, [new(s.First, 1)]), default));
        }
        var outcomes = await Task.WhenAll(Buy(s.CustomerId), Buy(otherCustomer));
        Assert.Single(outcomes, item => item is null);
        Assert.Equal("insufficient_stock", Assert.IsType<ConflictException>(Assert.Single(outcomes, item => item is not null)).Code);
        await using var verify = sql.CreateContext();
        Assert.Equal(0, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == s.First)).OnHand);
        var sales = await verify.InventoryMovements.Where(item => item.ProductId == s.First && item.Type == MovementType.Sale).ToListAsync();
        Assert.Single(sales);
        Assert.Equal(1, await verify.OrderLines.CountAsync(item => item.ProductId == s.First));
        Assert.Equal(ordersBefore + 1, await verify.Orders.CountAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Database_rejects_duplicate_sale_source_or_mismatched_product(bool mismatchedProduct)
    {
        var s = await SetupAsync();
        int lineId;
        await using (var context = sql.CreateContext())
        {
            var order = await Service(context).CreateAsync(s.Actor, new(s.CustomerId, [new(s.First, 1)]), default);
            lineId = order.Lines[0].Id;
        }
        await using var invalid = sql.CreateContext();
        invalid.InventoryMovements.Add(InventoryMovement.Create(mismatchedProduct ? s.Second : s.First, -1, 0, MovementType.Sale, s.Actor.UserId, null, DateTimeOffset.UtcNow, lineId));
        await Assert.ThrowsAsync<DbUpdateException>(() => invalid.SaveChangesAsync());
        await using var verify = sql.CreateContext();
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(item => item.OrderLineId == lineId));
        Assert.Equal(1, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == s.First)).OnHand);
    }

    [Fact]
    public async Task Historical_order_survives_reprice_product_and_customer_soft_deletion()
    {
        var s = await SetupAsync();
        await using var context = sql.CreateContext();
        var order = await Service(context).CreateAsync(s.Actor, new(s.CustomerId, [new(s.First, 2)]), default);
        var catalog = new CatalogService(new EfCatalogData(context), TimeProvider.System);
        var product = await catalog.GetProductAsync(s.Actor, s.First, default);
        await catalog.UpdateProductAsync(s.Actor, s.First, new(product.CategoryId, "Changed", 999), default);
        await catalog.DeleteProductAsync(s.Actor, s.First, default);
        await new CustomerService(new EfCustomerData(context), TimeProvider.System).DeleteAsync(s.Actor, s.CustomerId, default);
        await using var verify = sql.CreateContext();
        var read = await Service(verify).GetAsync(s.Actor, order.Id, default);
        Assert.Equal(40, read.Total);
        Assert.Equal("First", Assert.Single(read.Lines).NameSnapshot);
        Assert.Equal(20, read.Lines[0].UnitPriceSnapshot);
    }

    [Fact]
    public async Task Lost_commit_ack_reports_unknown_without_replaying_successful_commit()
    {
        var s = await SetupAsync();
        await using var context = sql.CreateContext();
        var data = new LostAck(new EfOrderData(context));
        var error = await Assert.ThrowsAsync<CommitOutcomeUnknownException>(() => Service(context, data).CreateAsync(s.Actor, new(s.CustomerId, [new(s.First, 1)]), default));
        await using var verify = sql.CreateContext();
        Assert.Equal(1, (await Service(verify).GetAsync(s.Actor, error.OrderId, default)).Lines[0].Quantity);
        Assert.Equal(1, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == s.First)).OnHand);
        Assert.Equal(1, data.CommitCalls);
    }

    [Fact]
    public async Task Retry_with_same_idempotency_key_after_lost_ack_returns_the_committed_order_once()
    {
        var s = await SetupAsync();
        var key = Guid.NewGuid().ToString();
        CommitOutcomeUnknownException error;
        await using (var context = sql.CreateContext())
            error = await Assert.ThrowsAsync<CommitOutcomeUnknownException>(() =>
                Service(context, new LostAck(new EfOrderData(context))).CreateAsync(s.Actor, new(s.CustomerId, [new(s.First, 1)]), key, default));
        await using var retry = sql.CreateContext();
        var (order, replayed) = await Service(retry).CreateAsync(s.Actor, new(s.CustomerId, [new(s.First, 1)]), key, default);
        Assert.True(replayed);
        Assert.Equal(error.OrderId, order.Id);
        await using var verify = sql.CreateContext();
        Assert.Equal(1, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == s.First)).OnHand);
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(item => item.ProductId == s.First && item.Type == MovementType.Sale));
    }

    [Fact]
    public async Task Concurrent_requests_with_one_key_and_no_redis_lock_create_exactly_one_order()
    {
        var s = await SetupAsync();
        var key = Guid.NewGuid().ToString();
        // Same customer: the second request queues on the customer lock, so every interleaving (early replay or PK conflict) must yield one order.
        int ordersBefore;
        await using (var before = sql.CreateContext()) ordersBefore = await before.Orders.CountAsync();
        async Task<(OrderDto Order, bool Replayed)> Send()
        {
            await using var context = sql.CreateContext();
            return await Service(context).CreateAsync(s.Actor, new(s.CustomerId, [new(s.First, 1)]), key, default);
        }
        var results = await Task.WhenAll(Send(), Send());
        Assert.Equal(results[0].Order.Id, results[1].Order.Id);
        Assert.Single(results, item => item.Replayed);
        await using var verify = sql.CreateContext();
        Assert.Equal(ordersBefore + 1, await verify.Orders.CountAsync());
        Assert.Equal(1, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == s.First)).OnHand);
        Assert.Equal(1, await verify.OrderIdempotencyKeys.CountAsync(item => item.Key == key));
    }

    [Theory]
    [InlineData("customer")]
    [InlineData("product")]
    public async Task Deleted_references_are_rejected_without_creating_an_order(string kind)
    {
        var s = await SetupAsync();
        await using var context = sql.CreateContext();
        if (kind == "customer") await new CustomerService(new EfCustomerData(context), TimeProvider.System).DeleteAsync(s.Actor, s.CustomerId, default);
        else { var product = await context.Products.SingleAsync(item => item.Id == s.First); product.Delete(); await context.SaveChangesAsync(); }
        var count = await context.Orders.CountAsync();
        await Assert.ThrowsAsync<NotFoundException>(() => Service(context).CreateAsync(s.Actor, new(s.CustomerId, [new(s.First, 1)]), default));
        Assert.Equal(count, await context.Orders.CountAsync());
    }

    private async Task<Sample> SetupAsync()
    {
        await sql.SeedAsync();
        await using var context = sql.CreateContext();
        var actor = new Actor(await context.UserAccounts.Where(item => item.NormalizedUserName == "BOOTSTRAP.ADMIN").Select(item => item.Id).SingleAsync(), UserRole.Admin);
        var customer = await new CustomerService(new EfCustomerData(context), TimeProvider.System).CreateAsync(actor, new("Order fixture"), default);
        var catalog = new CatalogService(new EfCatalogData(context), TimeProvider.System);
        var category = await catalog.CreateCategoryAsync(actor, new("Orders"), default);
        var first = await catalog.CreateProductAsync(actor, new(category.Id, Guid.NewGuid().ToString("N"), "First", 20), default);
        var second = await catalog.CreateProductAsync(actor, new(category.Id, Guid.NewGuid().ToString("N"), "Second", 30), default);
        var inventory = new InventoryService(new EfCatalogData(context), new EfInventoryWriter(context, new EfCatalogData(context)), new EfInventoryData(context), TimeProvider.System);
        await inventory.ReceiveAsync(actor, new(first.Id, 2), default);
        await inventory.ReceiveAsync(actor, new(second.Id, 2), default);
        return new(actor, customer.Id, first.Id, second.Id);
    }
    private sealed record Sample(Actor Actor, int CustomerId, int First, int Second);
    private static OrderService Service(OrderInventoryDbContext context, IOrderData? data = null) => new(data ?? new EfOrderData(context), new EfCustomerData(context),
        new EfCatalogData(context), new EfInventoryWriter(context, new EfCatalogData(context)), TimeProvider.System);
    private sealed class InjectedFailure : Exception;
    private sealed class FailSave(string kind) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (kind == "line" && eventData.Context!.ChangeTracker.Entries<OrderLine>().Any(entry => entry.State == EntityState.Added) ||
                kind == "movement" && eventData.Context!.ChangeTracker.Entries<InventoryMovement>().Any(entry => entry.State == EntityState.Added)) throw new InjectedFailure();
            return new(result);
        }
    }
    private sealed class ProductGate : DbCommandInterceptor
    {
        private int arrivals;
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("[Products] WITH (UPDLOCK", StringComparison.Ordinal) && Interlocked.Increment(ref arrivals) <= 2)
            { if (Volatile.Read(ref arrivals) == 2) ready.TrySetResult(); await ready.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken); }
            return result;
        }
    }
    private sealed class LostAck(IOrderData inner) : IOrderData
    {
        public int CommitCalls { get; private set; }
        public Task<OrderLifecycleState?> LockLifecycleAsync(int id, CancellationToken ct) => inner.LockLifecycleAsync(id, ct);
        public Task<bool> TryCancelAsync(int id, int actorId, DateTimeOffset now, string? reason, CancellationToken ct) => inner.TryCancelAsync(id, actorId, now, reason, ct);
        public Task<bool> TryCompleteAsync(int id, int actorId, DateTimeOffset now, CancellationToken ct) => inner.TryCompleteAsync(id, actorId, now, ct);
        public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken ct) => new Transaction(await inner.BeginTransactionAsync(ct), this);
        public void Add(Order order) => inner.Add(order);
        public Task SaveChangesAsync(CancellationToken ct) => inner.SaveChangesAsync(ct);
        public Task<OrderDto?> ReadAsync(int id, CancellationToken ct) => inner.ReadAsync(id, ct);
        public Task<PagedResult<OrderSummaryDto>> ListAsync(OrderListQuery query, CancellationToken ct) => inner.ListAsync(query, ct);
        public Task<OrderIdempotencyKey?> FindIdempotencyKeyAsync(int actorId, string key, CancellationToken ct) => inner.FindIdempotencyKeyAsync(actorId, key, ct);
        public void Add(OrderIdempotencyKey key) => inner.Add(key);
        public Task<int> DeleteIdempotencyKeysAsync(DateTimeOffset before, int? actorId, string? key, CancellationToken ct) => inner.DeleteIdempotencyKeysAsync(before, actorId, key, ct);
        private sealed class Transaction(IUnitOfWorkTransaction inner, LostAck owner) : IUnitOfWorkTransaction
        {
            public async Task CommitAsync(CancellationToken ct) { owner.CommitCalls++; await inner.CommitAsync(ct); throw new IOException("Injected lost commit acknowledgement"); }
            public ValueTask DisposeAsync() => inner.DisposeAsync();
        }
    }
}
