using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Common;
using OrderInventory.Application.Customers;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Orders;
using OrderInventory.Application.Tests.Catalog;
using OrderInventory.Domain.Customers;
using OrderInventory.Domain.Identity;
using OrderInventory.Domain.Inventory;
using OrderInventory.Domain.Orders;

namespace OrderInventory.Application.Tests.Orders;

public sealed class OrderServiceTests
{
    private readonly Store store = new();
    private readonly CatalogFake catalog = new();
    private static readonly Actor Staff = new(2, UserRole.Staff);
    private OrderService Service => new(store, store, catalog, store, TimeProvider.System);
    public OrderServiceTests() => catalog.Add(Domain.Catalog.Product.Create(1, "SERVER-SKU", "Server name", 25, null, DateTimeOffset.UnixEpoch));

    [Fact]
    public async Task Success_uses_server_snapshot_actor_and_one_sale_for_each_merged_line()
    {
        var result = await Service.CreateAsync(Staff, new(1, [new(1, 2), new(1, 3)]), default);
        Assert.Equal(125, result.Total);
        Assert.Equal(Staff.UserId, result.CreatedBy);
        Assert.Equal("SERVER-SKU", Assert.Single(result.Lines).SkuSnapshot);
        Assert.Equal(-5, Assert.Single(store.Changes).Delta);
        Assert.Equal(MovementType.Sale, store.Changes[0].Type);
        Assert.Equal(result.Lines[0].Id, store.Changes[0].OrderLineId);
        Assert.Equal(1, store.Commits);
    }
    [Theory]
    [InlineData("customer")]
    [InlineData("product")]
    [InlineData("writer")]
    [InlineData("save")]
    public async Task Failure_never_commits(string failure)
    {
        if (failure == "customer") store.Customer.Delete();
        if (failure == "product") catalog.Product.Delete();
        store.Failure = failure;
        await Assert.ThrowsAnyAsync<Exception>(() => Service.CreateAsync(Staff, new(1, [new(1, 1)]), default));
        Assert.Equal(0, store.Commits);
        Assert.Equal(1, store.Disposals);
    }
    [Fact]
    public async Task Commit_failure_reports_unknown_and_does_not_retry()
    {
        store.Failure = "commit";
        var error = await Assert.ThrowsAsync<CommitOutcomeUnknownException>(() => Service.CreateAsync(Staff, new(1, [new(1, 1)]), default));
        Assert.Equal(1, error.OrderId);
        Assert.Equal(1, store.Commits);
        Assert.Single(store.Changes);
    }
    [Fact]
    public async Task Invalid_actor_and_invalid_dto_do_not_open_transaction()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => Service.CreateAsync(new(0, UserRole.Admin), new(1, [new(1, 1)]), default));
        await Assert.ThrowsAsync<ValidationException>(() => Service.CreateAsync(Staff, new(0, []), default));
        Assert.Equal(0, store.Begins);
    }

    [Fact]
    public async Task Staff_list_passes_normalized_filters_without_an_owner_restriction()
    {
        var result = await Service.ListAsync(Staff, new() { Search = " SKU ", Status = "pending", CreatedBy = 1 }, default);
        Assert.Equal("SKU", store.LastQuery!.Search);
        Assert.Equal("Pending", store.LastQuery.Status);
        Assert.Equal(1, store.LastQuery.CreatedBy);
        Assert.Equal(20, result.PageSize);
        Assert.Equal(0, store.Begins);
    }

    [Fact]
    public async Task List_rejects_actor_and_query_before_reading_data()
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => Service.ListAsync(new(0, UserRole.Staff), new(), default));
        await Assert.ThrowsAsync<ValidationException>(() => Service.ListAsync(Staff, new() { PageSize = 101 }, default));
        Assert.Null(store.LastQuery);
    }

    private sealed class Store : IOrderData, ICustomerData, IInventoryWriter
    {
        public Customer Customer { get; } = Customer.Create("Customer", null, null, null, DateTimeOffset.UnixEpoch);
        public Order? Order { get; private set; }
        public List<StockChange> Changes { get; } = [];
        public string? Failure { get; set; }
        public int Begins, Commits, Disposals;
        public Store() => Customer.Id = 1;
        public OrderListQuery? LastQuery { get; private set; }
        public Task<OrderLifecycleState?> LockLifecycleAsync(int id, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> TryCancelAsync(int id, int actorId, DateTimeOffset now, string? reason, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> TryCompleteAsync(int id, int actorId, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
        public Task<PagedResult<OrderSummaryDto>> ListAsync(OrderListQuery query, CancellationToken ct)
        { LastQuery = query; return Task.FromResult(new PagedResult<OrderSummaryDto>([], query.Page, query.PageSize, 0)); }
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken ct) { Begins++; return Task.FromResult<IUnitOfWorkTransaction>(new Transaction(this)); }
        public void Add(Order order) => Order = order;
        public void Add(Customer customer) => throw new NotSupportedException();
        public void Add(CustomerAuditEntry entry) => throw new NotSupportedException();
        public Task<Customer?> FindAsync(int id, bool forUpdate, CancellationToken ct) => Task.FromResult<Customer?>(Customer);
        public Task<PagedResult<CustomerDto>> ListAsync(CustomerListQuery query, CancellationToken ct) => throw new NotSupportedException();
        public Task<PagedResult<CustomerAuditDto>> HistoryAsync(int id, CustomerHistoryQuery query, CancellationToken ct) => throw new NotSupportedException();
        public Task SaveChangesAsync(CancellationToken ct)
        {
            if (Failure == "save") throw new IOException("Injected save failure");
            typeof(Order).GetProperty(nameof(Domain.Orders.Order.Id))!.SetValue(Order, 1);
            foreach (var line in Order!.Lines) typeof(OrderLine).GetProperty(nameof(OrderLine.Id))!.SetValue(line, line.ProductId);
            return Task.CompletedTask;
        }
        public Task<OrderDto?> ReadAsync(int id, CancellationToken ct) => Task.FromResult<OrderDto?>(Order is null ? null : new(Order.Id, Order.CustomerId, Order.CreatedBy, Order.CreatedAt,
            Order.Status.ToString(), Order.Total, null, null, Order.Lines.Select(line => new OrderLineDto(line.Id, line.ProductId, line.Quantity, line.SkuSnapshot, line.NameSnapshot, line.UnitPriceSnapshot, line.LineTotal)).ToArray()));
        public Task<InventoryMovement> ApplyAsync(StockChange change, CancellationToken ct)
        {
            if (Failure == "writer") throw new ConflictException("insufficient_stock", "Insufficient stock");
            Changes.Add(change);
            return Task.FromResult(InventoryMovement.Create(change.ProductId, change.Delta, 0, change.Type, change.ActorId, null, change.OccurredAt, change.OrderLineId));
        }
        private sealed class Transaction(Store store) : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken ct) { store.Commits++; if (store.Failure == "commit") throw new IOException("Injected lost acknowledgement"); return Task.CompletedTask; }
            public ValueTask DisposeAsync() { store.Disposals++; return ValueTask.CompletedTask; }
        }
    }
}
