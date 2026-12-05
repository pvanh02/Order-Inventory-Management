using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Orders;
using OrderInventory.Domain.Identity;
using OrderInventory.Domain.Inventory;
using OrderInventory.Domain.Orders;

namespace OrderInventory.Application.Tests.Orders;

public sealed class CancellationServiceTests
{
    [Fact]
    public async Task Cancellation_uses_saved_quantities_sorted_products_and_commits_once()
    {
        var data=new Store();var result=await Service(data).CancelAsync(new(2,UserRole.Staff),1,new(" Reason "),default);
        Assert.Equal("Reason",result.CancellationReason);Assert.Equal(2,result.CancelledBy);Assert.Equal(new[]{1,2},data.Changes.Select(x=>x.ProductId));
        Assert.All(data.Changes,x=>{Assert.Equal(MovementType.CancellationReturn,x.Type);Assert.Equal(3,x.Delta);Assert.Equal(x.ProductId,x.OrderLineId);});
        Assert.Equal(1,data.Commits);Assert.Equal(1,data.Saves);
        var repeat=await Service(data).CancelAsync(new(1,UserRole.Admin),1,new("Changed"),default);
        Assert.Equal("Reason",repeat.CancellationReason);Assert.Equal(2,repeat.CancelledBy);Assert.Equal(2,data.Changes.Count);Assert.Equal(1,data.Commits);
    }
    [Theory]
    [InlineData("guard")]
    [InlineData("writer")]
    [InlineData("save")]
    [InlineData("missing")]
    [InlineData("forbidden")]
    public async Task Failure_never_commits(string failure)
    {
        var data=new Store{Failure=failure};var error=await Record.ExceptionAsync(()=>Service(data).CancelAsync(new(failure=="forbidden"?3:2,UserRole.Staff),1,new(),default));
        Assert.NotNull(error);Assert.Equal(0,data.Commits);
    }
    [Fact]
    public async Task Invalid_reason_rejected_before_transaction_and_lost_commit_ack_never_retries()
    {
        var data=new Store();await Assert.ThrowsAsync<ValidationException>(()=>Service(data).CancelAsync(new(2,UserRole.Staff),1,new(new string('x',513)),default));Assert.Equal(0,data.Begins);
        data.Failure="commit";Assert.Equal(1,(await Assert.ThrowsAsync<CommitOutcomeUnknownException>(()=>Service(data).CancelAsync(new(2,UserRole.Staff),1,new(),default))).OrderId);
        Assert.Equal(1,data.Commits);Assert.Equal(2,data.Changes.Count);
    }
    private static OrderService Service(Store data)=>new(data,null!,null!,data,TimeProvider.System);
    private sealed class Store:IOrderData,IInventoryWriter
    {
        public Task<OrderIdempotencyKey?> FindIdempotencyKeyAsync(int actorId, string key, CancellationToken ct) => throw new NotSupportedException();
        public void Add(OrderIdempotencyKey key) => throw new NotSupportedException();
        public Task<int> DeleteIdempotencyKeysAsync(DateTimeOffset before, int? actorId, string? key, CancellationToken ct) => throw new NotSupportedException();
        private OrderStatus status=OrderStatus.Pending;private string? reason;private DateTimeOffset? time;private int? actor;
        public string? Failure;public int Commits,Saves,Begins;public List<StockChange> Changes=[];
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken ct){Begins++;return Task.FromResult<IUnitOfWorkTransaction>(new Transaction(this));}
        public Task<OrderLifecycleState?> LockLifecycleAsync(int id,CancellationToken ct)=>Task.FromResult<OrderLifecycleState?>(Failure=="missing"?null:new(1,2,status));
        public Task<bool> TryCancelAsync(int id,int actorId,DateTimeOffset now,string? why,CancellationToken ct)
        {if(Failure=="guard")return Task.FromResult(false);status=OrderStatus.Cancelled;reason=why;time=now;actor=actorId;return Task.FromResult(true);}
        public Task<OrderDto?> ReadAsync(int id,CancellationToken ct)=>Task.FromResult<OrderDto?>(new(1,1,2,DateTimeOffset.UnixEpoch,status.ToString(),60,null,time,[new(2,2,3,"B","B",10,30),new(1,1,3,"A","A",10,30)]){CancelledBy=actor,CancellationReason=reason});
        public Task<InventoryMovement> ApplyAsync(StockChange change,CancellationToken ct){Changes.Add(change);if(Failure=="writer")throw new IOException();return Task.FromResult(InventoryMovement.Create(change.ProductId,change.Delta,3,change.Type,change.ActorId,change.Reason,change.OccurredAt,change.OrderLineId));}
        public Task SaveChangesAsync(CancellationToken ct){Saves++;if(Failure=="save")throw new IOException();return Task.CompletedTask;}
        public void Add(Order order)=>throw new NotSupportedException();
        public Task<bool> TryCompleteAsync(int id,int actorId,DateTimeOffset now,CancellationToken ct)=>throw new NotSupportedException();
        public Task<PagedResult<OrderSummaryDto>> ListAsync(OrderListQuery query,CancellationToken ct)=>throw new NotSupportedException();
        private sealed class Transaction(Store store):IUnitOfWorkTransaction
        {public Task CommitAsync(CancellationToken ct){store.Commits++;if(store.Failure=="commit")throw new IOException();return Task.CompletedTask;}public ValueTask DisposeAsync()=>ValueTask.CompletedTask;}
    }
}
