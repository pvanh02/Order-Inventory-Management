using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;
using OrderInventory.Application.Orders;
using OrderInventory.Application.Seeding;
using OrderInventory.Application.Tests.Catalog;
using OrderInventory.Application.Tests.Identity;
using OrderInventory.Domain.Orders;

namespace OrderInventory.Application.Tests.Seeding;

public sealed class OrderSeedServiceTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Marker_or_reserved_sku_prevents_mutation_and_credentials_lookup(bool alreadySeeded)
    {
        var owner = new Owner { Exists = alreadySeeded };
        var catalog = new CatalogFake { SkuExists = !alreadySeeded };
        var users = new FakeUserStore();
        // Unused ports intentionally fail if a guard incorrectly proceeds to the mutation workflow.
        var seed = new OrderSeedService(owner, catalog, null!, null!, owner, users, null!, TimeProvider.System);
        if (alreadySeeded) await seed.SeedAsync();
        else await Assert.ThrowsAsync<InvalidOperationException>(() => seed.SeedAsync());
        Assert.Equal(0, owner.Saves);
        Assert.Equal(0, owner.Commits);
        Assert.Equal(1, owner.Disposals);
        Assert.Empty(users.Events);
        Assert.Empty(catalog.Events);
    }
    private sealed class Owner : IOrderData, ISeedHistoryStore
    {
        public Task<OrderIdempotencyKey?> FindIdempotencyKeyAsync(int actorId, string key, CancellationToken ct) => throw new NotSupportedException();
        public void Add(OrderIdempotencyKey key) => throw new NotSupportedException();
        public Task<int> DeleteIdempotencyKeysAsync(DateTimeOffset before, int? actorId, string? key, CancellationToken ct) => throw new NotSupportedException();
        public bool Exists { get; init; }
        public int Saves, Commits, Disposals;
        public Task<OrderLifecycleState?> LockLifecycleAsync(int id, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> TryCancelAsync(int id, int actorId, DateTimeOffset now, string? reason, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> TryCompleteAsync(int id, int actorId, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken ct) => Task.FromResult<IUnitOfWorkTransaction>(new Transaction(this));
        public Task<bool> ExistsAsync(string version, string unit, CancellationToken ct) => Task.FromResult(Exists);
        public void Add(string version, string unit, DateTimeOffset time) => throw new InvalidOperationException("Unexpected marker mutation");
        public void Add(Order order) => throw new InvalidOperationException("Unexpected order mutation");
        public Task SaveChangesAsync(CancellationToken ct) { Saves++; return Task.CompletedTask; }
        public Task<OrderDto?> ReadAsync(int id, CancellationToken ct) => throw new NotSupportedException();
        public Task<PagedResult<OrderSummaryDto>> ListAsync(OrderListQuery query, CancellationToken ct) => throw new NotSupportedException();
        private sealed class Transaction(Owner owner) : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken ct) { owner.Commits++; return Task.CompletedTask; }
            public ValueTask DisposeAsync() { owner.Disposals++; return ValueTask.CompletedTask; }
        }
    }
}
