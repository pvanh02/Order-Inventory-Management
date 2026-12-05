using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Inventory;
using OrderInventory.Application.Seeding;
using OrderInventory.Domain.Inventory;
using OrderInventory.Infrastructure.Identity;
using OrderInventory.Infrastructure.Persistence;
using OrderInventory.Testing;

namespace OrderInventory.Infrastructure.Tests.Catalog;

[Collection(SqlServerCollection.Name)]
public sealed class SqlCatalogInventoryTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task Product_creation_is_atomic_and_zero_opening_stock_has_no_movement()
    {
        var sample = await SampleAsync();
        await using var verify = fixture.CreateContext();
        Assert.Equal(0, await verify.InventoryBalances.Where(item => item.ProductId == sample.ProductId).Select(item => item.OnHand).SingleAsync());
        Assert.False(await verify.InventoryMovements.AnyAsync(item => item.ProductId == sample.ProductId));

        var sku = "ROLLBACK-" + Guid.NewGuid().ToString("N");
        await using (var failing = fixture.CreateContext(new FailSaveFor<InventoryBalance>()))
            await Assert.ThrowsAsync<InjectedFailure>(() => Catalog(failing).CreateProductAsync(sample.Actor,
                new(sample.CategoryId, sku, "Rollback", 1), default));
        Assert.False(await verify.Products.AnyAsync(item => item.Sku == sku));
    }

    [Fact]
    public async Task Concurrent_case_insensitive_sku_insert_has_one_winner_and_deleted_sku_stays_reserved()
    {
        var sample = await SampleAsync();
        var sku = "RACE-" + Guid.NewGuid().ToString("N");
        var barrier = new BeforeCommand("INSERT INTO [Products]");
        async Task<Exception?> InsertAsync(string value)
        {
            await using var context = fixture.CreateContext(barrier);
            var product = OrderInventory.Domain.Catalog.Product.Create(sample.CategoryId, value, "Race", 1, null, DateTimeOffset.UtcNow);
            context.Products.Add(product);
            // Bypass application normalization to prove the real SQL collation/unique index.
            context.Entry(product).Property(item => item.Sku).CurrentValue = value;
            return await Record.ExceptionAsync(() => new EfCatalogData(context).SaveChangesAsync(default));
        }
        var results = await Task.WhenAll(InsertAsync(sku.ToLowerInvariant()), InsertAsync(sku));
        Assert.Single(results, result => result is null);
        Assert.Equal("duplicate_sku", Assert.IsType<ConflictException>(Assert.Single(results, result => result is not null)).Code);

        await using var deletion = fixture.CreateContext();
        await Catalog(deletion).DeleteProductAsync(sample.Actor, sample.ProductId, default);
        var deleted = await deletion.Products.AsNoTracking().SingleAsync(item => item.Id == sample.ProductId);
        await Assert.ThrowsAsync<ConflictException>(() => Catalog(deletion).CreateProductAsync(sample.Actor,
            new(sample.CategoryId, deleted.Sku.ToLowerInvariant(), "No reuse", 1), default));
    }

    [Fact]
    public async Task Receipt_and_adjustment_rollback_stock_when_history_save_fails()
    {
        var sample = await SampleAsync();
        await using (var context = fixture.CreateContext())
            await Inventory(context).ReceiveAsync(sample.Actor, new(sample.ProductId, 5), default);
        await using (var failing = fixture.CreateContext(new FailSaveFor<InventoryMovement>()))
            await Assert.ThrowsAsync<InjectedFailure>(() => Inventory(failing).AdjustAsync(sample.Actor, new(sample.ProductId, -2, "Count"), default));
        await using var verify = fixture.CreateContext();
        Assert.Equal(5, await new EfCatalogData(verify).ReadOnHandAsync(sample.ProductId, default));
        var history = await verify.InventoryMovements.Where(item => item.ProductId == sample.ProductId).ToListAsync();
        Assert.Equal(5, Assert.Single(history).BalanceAfter);
    }

    [Fact]
    public async Task Concurrent_receipts_produce_ordered_balance_chain_without_lost_updates()
    {
        var sample = await SampleAsync();
        var barrier = new BeforeCommand("[Products] WITH (UPDLOCK");
        async Task ReceiveAsync(int quantity)
        {
            await using var context = fixture.CreateContext(barrier);
            await Inventory(context).ReceiveAsync(sample.Actor, new(sample.ProductId, quantity), default);
        }
        await Task.WhenAll(ReceiveAsync(3), ReceiveAsync(7));
        await using var verify = fixture.CreateContext();
        var movements = await verify.InventoryMovements.Where(item => item.ProductId == sample.ProductId).OrderBy(item => item.Id).ToListAsync();
        Assert.Equal(2, movements.Count);
        var running = 0;
        foreach (var movement in movements) { running += movement.Delta; Assert.Equal(running, movement.BalanceAfter); }
        Assert.Equal(10, running);
        Assert.Equal(10, await new EfCatalogData(verify).ReadOnHandAsync(sample.ProductId, default));
    }

    [Fact]
    public async Task Competing_negative_adjustments_cannot_make_stock_negative()
    {
        var sample = await SampleAsync();
        await using (var setup = fixture.CreateContext()) await Inventory(setup).ReceiveAsync(sample.Actor, new(sample.ProductId, 1), default);
        var barrier = new BeforeCommand("[Products] WITH (UPDLOCK");
        async Task<Exception?> AdjustAsync()
        {
            await using var context = fixture.CreateContext(barrier);
            return await Record.ExceptionAsync(() => Inventory(context).AdjustAsync(sample.Actor, new(sample.ProductId, -1, "Count"), default));
        }
        var results = await Task.WhenAll(AdjustAsync(), AdjustAsync());
        Assert.Single(results, result => result is null);
        Assert.Equal("insufficient_stock", Assert.IsType<ConflictException>(Assert.Single(results, result => result is not null)).Code);
        await using var verify = fixture.CreateContext();
        Assert.Equal(0, await new EfCatalogData(verify).ReadOnHandAsync(sample.ProductId, default));
        Assert.Equal(2, await verify.InventoryMovements.CountAsync(item => item.ProductId == sample.ProductId));
    }

    [Fact]
    public async Task Overflow_is_rejected_and_sql_constraint_guards_out_of_band_negative_stock()
    {
        var sample = await SampleAsync();
        await using (var context = fixture.CreateContext())
        {
            await Inventory(context).ReceiveAsync(sample.Actor, new(sample.ProductId, int.MaxValue), default);
            var error = await Assert.ThrowsAsync<ConflictException>(() => Inventory(context).ReceiveAsync(sample.Actor, new(sample.ProductId, 1), default));
            Assert.Equal("stock_overflow", error.Code);
        }
        await using var verify = fixture.CreateContext();
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => verify.Database.ExecuteSqlInterpolatedAsync($"UPDATE [InventoryBalances] SET [OnHand] = -1 WHERE [ProductId] = {sample.ProductId}"));
        Assert.Equal(int.MaxValue, await new EfCatalogData(verify).ReadOnHandAsync(sample.ProductId, default));
        Assert.Equal(1, await verify.InventoryMovements.CountAsync(item => item.ProductId == sample.ProductId));
    }

    [Fact]
    public async Task Receipt_vs_product_delete_and_assignment_vs_category_delete_preserve_active_references()
    {
        var sample = await SampleAsync();
        var productGate = new BeforeCommand("[Products] WITH (UPDLOCK");
        async Task<Exception?> DeleteProductAsync()
        {
            await using var context = fixture.CreateContext(productGate);
            return await Record.ExceptionAsync(() => Catalog(context).DeleteProductAsync(sample.Actor, sample.ProductId, default));
        }
        async Task<Exception?> ReceiveAsync()
        {
            await using var context = fixture.CreateContext(productGate);
            return await Record.ExceptionAsync(() => Inventory(context).ReceiveAsync(sample.Actor, new(sample.ProductId, 1), default));
        }
        var productResults = await Task.WhenAll(DeleteProductAsync(), ReceiveAsync());
        Assert.Single(productResults, result => result is null);
        Assert.IsAssignableFrom<AppException>(Assert.Single(productResults, result => result is not null));
        await using (var verify = fixture.CreateContext())
        {
            var product = await verify.Products.AsNoTracking().SingleAsync(item => item.Id == sample.ProductId);
            var quantity = await new EfCatalogData(verify).ReadOnHandAsync(sample.ProductId, default);
            Assert.True(!product.IsDeleted || quantity == 0);
        }

        int emptyCategoryId;
        await using (var setup = fixture.CreateContext())
            emptyCategoryId = (await Catalog(setup).CreateCategoryAsync(sample.Actor, new("Race category"), default)).Id;
        var categoryGate = new BeforeCommand("[Categories] WITH (UPDLOCK");
        async Task<Exception?> AssignAsync()
        {
            await using var context = fixture.CreateContext(categoryGate);
            return await Record.ExceptionAsync(() => Catalog(context).CreateProductAsync(sample.Actor,
                new(emptyCategoryId, "ASSIGN-" + Guid.NewGuid().ToString("N"), "Assignment", 1), default));
        }
        async Task<Exception?> DeleteCategoryAsync()
        {
            await using var context = fixture.CreateContext(categoryGate);
            return await Record.ExceptionAsync(() => Catalog(context).DeleteCategoryAsync(sample.Actor, emptyCategoryId, default));
        }
        var categoryResults = await Task.WhenAll(AssignAsync(), DeleteCategoryAsync());
        Assert.Single(categoryResults, result => result is null);
        await using var final = fixture.CreateContext();
        var category = await final.Categories.AsNoTracking().SingleAsync(item => item.Id == emptyCategoryId);
        Assert.False(category.IsDeleted && await final.Products.AnyAsync(item => item.CategoryId == emptyCategoryId && !item.IsDeleted));
    }

    [Fact]
    public async Task Writer_refuses_autocommit_and_movement_history_survives_soft_delete()
    {
        var sample = await SampleAsync();
        await using var context = fixture.CreateContext();
        var writer = new EfInventoryWriter(context, new EfCatalogData(context));
        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.ApplyAsync(new(sample.ProductId, 1, MovementType.Receipt,
            sample.Actor.UserId, null, DateTimeOffset.UtcNow), default));
        await Inventory(context).ReceiveAsync(sample.Actor, new(sample.ProductId, 2), default);
        await Inventory(context).AdjustAsync(sample.Actor, new(sample.ProductId, -2, "Count"), default);
        await Catalog(context).DeleteProductAsync(sample.Actor, sample.ProductId, default);
        await Catalog(context).DeleteProductAsync(sample.Actor, sample.ProductId, default);
        var movements = await new EfInventoryData(context).MovementsAsync(new() { ProductId = sample.ProductId }, default);
        Assert.Equal(2, movements.TotalCount);
        Assert.All(movements.Items, item => Assert.True(item.ProductIsDeleted));
        Assert.Null(await new EfCatalogData(context).ReadProductAsync(sample.ProductId, default));
    }

    [Fact]
    public async Task Product_filters_paging_and_tie_breakers_are_executed_on_sql()
    {
        var sample = await SampleAsync();
        await using var context = fixture.CreateContext();
        var catalog = Catalog(context);
        var second = await catalog.CreateProductAsync(sample.Actor, new(sample.CategoryId, "PAGE-" + Guid.NewGuid().ToString("N"), "Same", 100), default);
        var third = await catalog.CreateProductAsync(sample.Actor, new(sample.CategoryId, "PAGE-" + Guid.NewGuid().ToString("N"), "Same", 100), default);
        var page = await catalog.ListProductsAsync(sample.Actor, new() { CategoryId = sample.CategoryId, MinPrice = 100, MaxPrice = 100, Search = "Same", Sort = "unitPrice", PageSize = 1, Page = 2 }, default);
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(third.Id, Assert.Single(page.Items).Id);
        Assert.True(second.Id < third.Id);
        await Inventory(context).ReceiveAsync(sample.Actor, new(second.Id, 2), default);
        var stock = await catalog.ListProductsAsync(sample.Actor, new() { CategoryId = sample.CategoryId, InStock = true, Sort = "-onHand" }, default);
        Assert.Equal(second.Id, Assert.Single(stock.Items).Id);
        var empty = await catalog.ListProductsAsync(sample.Actor, new() { CategoryId = sample.CategoryId, Page = int.MaxValue }, default);
        Assert.Empty(empty.Items);
        Assert.Equal(3, empty.TotalCount);
    }

    [Fact]
    public async Task Movement_filters_use_actor_type_half_open_time_interval_and_stable_paging()
    {
        var sample = await SampleAsync();
        await using var context = fixture.CreateContext();
        var staffId = await context.UserAccounts.Where(item => item.NormalizedUserName == "BOOTSTRAP.STAFF").Select(item => item.Id).SingleAsync();
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        InventoryService At(DateTimeOffset time)
        {
            var data = new EfCatalogData(context);
            return new(data, new EfInventoryWriter(context, data), new EfInventoryData(context), new FrozenClock(time));
        }
        await At(start).ReceiveAsync(sample.Actor, new(sample.ProductId, 2), default);
        await At(start.AddHours(1)).ReceiveAsync(new(staffId, OrderInventory.Domain.Identity.UserRole.Staff), new(sample.ProductId, 3), default);
        await At(start.AddHours(2)).AdjustAsync(sample.Actor, new(sample.ProductId, -1, "Count"), default);
        var reads = new EfInventoryData(context);
        var middle = await reads.MovementsAsync(new()
        {
            ProductId = sample.ProductId, ActorId = staffId, Type = "Receipt",
            From = start.AddHours(1).ToOffset(TimeSpan.FromHours(7)), To = start.AddHours(2), Sort = "-occurredAt"
        }, default);
        Assert.Equal(1, middle.TotalCount);
        Assert.Equal(3, Assert.Single(middle.Items).Delta);
        var boundary = await reads.MovementsAsync(new() { ProductId = sample.ProductId, From = start, To = start.AddHours(1) }, default);
        Assert.Equal(2, Assert.Single(boundary.Items).Delta);
        var page = await reads.MovementsAsync(new() { ProductId = sample.ProductId, Sort = "-occurredAt", PageSize = 1, Page = 2 }, default);
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(5, Assert.Single(page.Items).BalanceAfter);
    }

    private sealed class FrozenClock(DateTimeOffset time) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => time;
    }

    private async Task<Sample> SampleAsync()
    {
        await fixture.SeedAsync();
        await using var context = fixture.CreateContext();
        var actor = new Actor(await context.UserAccounts.Where(item => item.NormalizedUserName == "BOOTSTRAP.ADMIN").Select(item => item.Id).SingleAsync(), OrderInventory.Domain.Identity.UserRole.Admin);
        var category = await Catalog(context).CreateCategoryAsync(actor, new("Test category"), default);
        var product = await Catalog(context).CreateProductAsync(actor, new(category.Id, "TEST-" + Guid.NewGuid().ToString("N"), "Test product", 10), default);
        return new(actor, category.Id, product.Id);
    }

    private sealed record Sample(Actor Actor, int CategoryId, int ProductId);
    private static CatalogService Catalog(OrderInventoryDbContext context) => new(new EfCatalogData(context), TimeProvider.System);
    private static InventoryService Inventory(OrderInventoryDbContext context) => new(new EfCatalogData(context),
        new EfInventoryWriter(context, new EfCatalogData(context)), new EfInventoryData(context), TimeProvider.System);
    private sealed class InjectedFailure : Exception;
    private sealed class FailSaveFor<T> : SaveChangesInterceptor where T : class
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<T>().Any(entry => entry.State == EntityState.Added)) throw new InjectedFailure();
            return new(result);
        }
    }

    private sealed class BeforeCommand(string match) : DbCommandInterceptor
    {
        private int arrivals;
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains(match, StringComparison.Ordinal) && Interlocked.Increment(ref arrivals) <= 2)
            {
                if (Volatile.Read(ref arrivals) == 2) ready.TrySetResult();
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }
            return result;
        }
    }
}
