using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Inventory;
using OrderInventory.Application.Seeding;
using OrderInventory.Domain.Identity;
using OrderInventory.Infrastructure.Identity;
using OrderInventory.Infrastructure.Persistence;
using OrderInventory.Testing;

namespace OrderInventory.Infrastructure.Tests.Catalog;

public sealed class SqlCatalogSeedTests
{
    [Fact]
    public async Task Failed_catalog_marker_save_rolls_back_products_stock_and_history_then_restart_completes()
    {
        var fixture = new SqlServerFixture();
        await fixture.InitializeAsync();
        try
        {
            await fixture.SeedAsync();
            await using (var failing = fixture.CreateContext(new FailMarker()))
                await Assert.ThrowsAsync<InjectedFailure>(() => Seed(failing).SeedAsync());
            await using (var before = fixture.CreateContext())
            {
                Assert.Equal(0, await before.Products.CountAsync());
                Assert.Equal(0, await before.Categories.CountAsync());
                Assert.Equal(0, await before.InventoryBalances.CountAsync());
                Assert.Equal(0, await before.InventoryMovements.CountAsync());
                Assert.False(await before.SeedHistory.AnyAsync(item => item.SeedUnitKey == "catalog-inventory"));
            }
            await using var restarted = fixture.CreateContext();
            await Seed(restarted).SeedAsync();
            Assert.Equal(2, await restarted.Products.CountAsync());
            Assert.Equal(2, await restarted.InventoryMovements.CountAsync());
            Assert.Equal(30, await restarted.InventoryBalances.SumAsync(item => item.OnHand));
            Assert.Equal(1, await restarted.SeedHistory.CountAsync(item => item.SeedUnitKey == "catalog-inventory"));
        }
        finally { await fixture.DisposeAsync(); }
    }

    [Fact]
    public async Task Lost_catalog_commit_acknowledgment_and_restart_do_not_duplicate_or_reset_user_changes()
    {
        var fixture = new SqlServerFixture();
        await fixture.InitializeAsync();
        try
        {
            await fixture.SeedAsync();
            await using (var failing = fixture.CreateContext(new LoseAcknowledgment()))
                await Assert.ThrowsAsync<InjectedFailure>(() => Seed(failing).SeedAsync());
            int productId;
            await using (var edit = fixture.CreateContext())
            {
                var adminId = await edit.UserAccounts.Where(item => item.Role == UserRole.Admin).Select(item => item.Id).SingleAsync();
                var product = await edit.Products.SingleAsync(item => item.Sku == "DEMO-COFFEE");
                productId = product.Id;
                product.Update(product.CategoryId, "User-edited name", 33000, null);
                await edit.SaveChangesAsync();
                var data = new EfCatalogData(edit);
                await new InventoryService(data, new EfInventoryWriter(edit, data), new EfInventoryData(edit), TimeProvider.System)
                    .AdjustAsync(new Actor(adminId, UserRole.Admin), new(productId, -1, "User correction"), default);
            }
            await using var restarted = fixture.CreateContext();
            await Seed(restarted).SeedAsync();
            Assert.Equal(2, await restarted.Products.CountAsync());
            Assert.Equal(3, await restarted.InventoryMovements.CountAsync());
            Assert.Equal(9, await new EfCatalogData(restarted).ReadOnHandAsync(productId, default));
            Assert.Equal("User-edited name", await restarted.Products.Where(item => item.Id == productId).Select(item => item.Name).SingleAsync());
            Assert.Equal(1, await restarted.SeedHistory.CountAsync(item => item.SeedUnitKey == "catalog-inventory"));
        }
        finally { await fixture.DisposeAsync(); }
    }

    private static CatalogSeedService Seed(OrderInventoryDbContext context)
    {
        var data = new EfCatalogData(context);
        return new(data, new EfInventoryWriter(context, data), new EfSeedHistoryStore(context), new EfUserStore(context), TimeProvider.System);
    }

    private sealed class InjectedFailure : Exception;
    private sealed class FailMarker : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<SeedHistory>().Any(entry => entry.State == EntityState.Added && entry.Entity.SeedUnitKey == "catalog-inventory"))
                throw new InjectedFailure();
            return new(result);
        }
    }
    private sealed class LoseAcknowledgment : DbTransactionInterceptor
    {
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default) => throw new InjectedFailure();
    }
}
