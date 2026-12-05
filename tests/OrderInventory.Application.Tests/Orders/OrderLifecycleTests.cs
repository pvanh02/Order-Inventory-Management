using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Orders;
using OrderInventory.Domain.Identity;
using OrderInventory.Domain.Orders;

namespace OrderInventory.Application.Tests.Orders;

public sealed class OrderLifecycleTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 7, 0, 0, TimeSpan.Zero);
    [Theory]
    [InlineData(UserRole.Admin, 1, OrderStatus.Pending, true)]
    [InlineData(UserRole.Staff, 2, OrderStatus.Pending, true)]
    [InlineData(UserRole.Admin, 1, OrderStatus.Completed, false)]
    [InlineData(UserRole.Staff, 2, OrderStatus.Completed, false)]
    public void Policy_accepts_authorized_transition_and_repeat(UserRole role, int id, OrderStatus status, bool changes) =>
        Assert.Equal(changes, OrderLifecyclePolicy.ShouldComplete(new(id, role), new(1, 2, status)));

    [Theory]
    [InlineData(OrderStatus.Pending)]
    [InlineData(OrderStatus.Completed)]
    [InlineData(OrderStatus.Cancelled)]
    public void Nonowner_is_forbidden_before_state_or_repeat(OrderStatus status) =>
        Assert.Throws<ForbiddenException>(() => OrderLifecyclePolicy.ShouldComplete(new(3, UserRole.Staff), new(1, 2, status)));

    [Fact]
    public void Cancelled_cannot_be_completed() => Assert.Equal("invalid_order_state",
        Assert.Throws<ConflictException>(() => OrderLifecyclePolicy.ShouldComplete(new(1, UserRole.Admin), new(1, 2, OrderStatus.Cancelled))).Code);

    [Fact]
    public async Task Service_sets_server_actor_time_and_commits_without_inventory_dependencies()
    {
        var data = new Store();
        var result = await Service(data).CompleteAsync(new(2, UserRole.Staff), 1, default);
        Assert.Equal("Completed", result.Status); Assert.Equal(Now, result.CompletedAt); Assert.Equal(2, result.CompletedBy);
        Assert.Equal(1, data.Updates); Assert.Equal(1, data.Commits); Assert.Equal(1, data.Disposals);
    }
    [Fact]
    public async Task Repeat_preserves_first_actor_time_without_update_or_commit()
    {
        var data = new Store();
        await Service(data).CompleteAsync(new(2, UserRole.Staff), 1, default);
        var result = await new OrderService(data, null!, null!, null!, new Clock(Now.AddDays(1))).CompleteAsync(new(1, UserRole.Admin), 1, default);
        Assert.Equal(Now, result.CompletedAt); Assert.Equal(2, result.CompletedBy);
        Assert.Equal(1, data.Updates); Assert.Equal(1, data.Commits); Assert.Equal(2, data.Disposals);
    }
    [Theory]
    [InlineData("missing")]
    [InlineData("forbidden")]
    [InlineData("guard")]
    [InlineData("read")]
    public async Task Known_failure_never_commits(string failure)
    {
        var data = new Store { Failure = failure };
        var error = await Record.ExceptionAsync(() => Service(data).CompleteAsync(new(failure == "forbidden" ? 3 : 2, UserRole.Staff), 1, default));
        if (failure == "missing") Assert.IsType<NotFoundException>(error);
        else if (failure == "forbidden") Assert.IsType<ForbiddenException>(error);
        else if (failure == "guard") Assert.Equal("invalid_order_state", Assert.IsType<ConflictException>(error).Code);
        else Assert.IsType<IOException>(error);
        Assert.Equal(0, data.Commits); Assert.Equal(1, data.Disposals);
    }
    [Fact]
    public async Task Invalid_actor_is_rejected_before_transaction()
    {
        var data = new Store();
        await Assert.ThrowsAsync<ForbiddenException>(() => Service(data).CompleteAsync(new(0, UserRole.Admin), 1, default));
        Assert.Equal(0, data.Begins);
    }
    [Fact]
    public async Task Lost_commit_ack_reports_reconciliation_id_without_retry()
    {
        var data = new Store { Failure = "commit" };
        var error = await Assert.ThrowsAsync<CommitOutcomeUnknownException>(() => Service(data).CompleteAsync(new(2, UserRole.Staff), 1, default));
        Assert.Equal(1, error.OrderId); Assert.Equal(1, data.Updates); Assert.Equal(1, data.Commits);
    }
    [Fact]
    public void Completed_filter_is_normalized() => Assert.Equal("Completed", OrderQueryValidation.Normalize(new() { Status = " completed " }).Status);

    private static OrderService Service(Store store) => new(store, null!, null!, null!, new Clock(Now));
    private sealed class Clock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
    private sealed class Store : IOrderData
    {
        public Task<OrderIdempotencyKey?> FindIdempotencyKeyAsync(int actorId, string key, CancellationToken ct) => throw new NotSupportedException();
        public void Add(OrderIdempotencyKey key) => throw new NotSupportedException();
        public Task<int> DeleteIdempotencyKeysAsync(DateTimeOffset before, int? actorId, string? key, CancellationToken ct) => throw new NotSupportedException();
        private OrderStatus status = OrderStatus.Pending;
        private DateTimeOffset? completedAt;
        private int? completedBy;
        public string? Failure { get; init; }
        public int Begins, Updates, Commits, Disposals;
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken ct) { Begins++; return Task.FromResult<IUnitOfWorkTransaction>(new Transaction(this)); }
        public Task<OrderLifecycleState?> LockLifecycleAsync(int id, CancellationToken ct) => Task.FromResult<OrderLifecycleState?>(Failure == "missing" ? null : new(1, 2, status));
        public Task<bool> TryCancelAsync(int id, int actorId, DateTimeOffset now, string? reason, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> TryCompleteAsync(int id, int actorId, DateTimeOffset now, CancellationToken ct)
        {
            Updates++;
            if (Failure == "guard") return Task.FromResult(false);
            status = OrderStatus.Completed; completedAt = now; completedBy = actorId;
            return Task.FromResult(true);
        }
        public Task<OrderDto?> ReadAsync(int id, CancellationToken ct)
        {
            if (Failure == "read") throw new IOException("Injected read failure");
            return Task.FromResult<OrderDto?>(new(1, 1, 2, Now.AddDays(-1), status.ToString(), 10, completedAt, null, []) { CompletedBy = completedBy });
        }
        public void Add(Order order) => throw new NotSupportedException();
        public Task SaveChangesAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<PagedResult<OrderSummaryDto>> ListAsync(OrderListQuery query, CancellationToken ct) => throw new NotSupportedException();
        private sealed class Transaction(Store store) : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken ct) { store.Commits++; if(store.Failure == "commit") throw new IOException("Injected lost acknowledgement"); return Task.CompletedTask; }
            public ValueTask DisposeAsync() { store.Disposals++; return ValueTask.CompletedTask; }
        }
    }
}
