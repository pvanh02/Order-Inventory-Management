using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;
using OrderInventory.Application.Customers;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Inventory;
using OrderInventory.Application.Orders;
using OrderInventory.Domain.Identity;
using OrderInventory.Domain.Orders;
using OrderInventory.Domain.Inventory;
using OrderInventory.Infrastructure.Persistence;
using OrderInventory.Testing;

namespace OrderInventory.Infrastructure.Tests.Orders;

public sealed class OrderLifecycleSqlTests : IAsyncLifetime
{
    private readonly SqlServerFixture sql = new();
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 12, 0, 0, TimeSpan.Zero);
    public async Task InitializeAsync() { await sql.InitializeAsync(); await sql.SeedAsync(); }
    public Task DisposeAsync() => sql.DisposeAsync();

    [Fact]
    public async Task Complete_and_repeat_preserve_snapshot_stock_history_first_actor_time_and_rowversion()
    {
        var s = await SampleAsync();
        byte[] version;
        await using (var context = sql.CreateContext())
        {
            // Historical order completion does not require an active product or customer.
            await new CatalogService(new EfCatalogData(context), TimeProvider.System).DeleteProductAsync(s.Admin, s.Product, default);
            await new CustomerService(new EfCustomerData(context), TimeProvider.System).DeleteAsync(s.Admin, s.Customer, default);
            var completed = await Orders(context).CompleteAsync(s.Staff, s.Order.Id, default);
            Assert.Equal("Completed", completed.Status); Assert.Equal(Now, completed.CompletedAt); Assert.Equal(s.Staff.UserId, completed.CompletedBy);
            Assert.Equal(s.Order.Lines, completed.Lines); Assert.Equal(s.Order.Total, completed.Total);
            version = (await context.Orders.AsNoTracking().SingleAsync()).RowVersion;
            var repeated = await Orders(context, Now.AddDays(1)).CompleteAsync(s.Admin, s.Order.Id, default);
            Assert.Equivalent(completed, repeated, strict: true);
        }
        await using var verify = sql.CreateContext();
        Assert.Equal(version, (await verify.Orders.SingleAsync()).RowVersion);
        Assert.Equal(0, (await verify.InventoryBalances.SingleAsync()).OnHand);
        Assert.Equal(2, await verify.InventoryMovements.CountAsync());
        var page = await Orders(verify).ListAsync(s.Admin, new() { Status = "completed", ProductId = s.Product }, default);
        Assert.Equal("Completed", Assert.Single(page.Items).Status);
        Assert.Empty((await Orders(verify).ListAsync(s.Staff, new() { Status = "Pending" }, default)).Items);
    }
    [Fact]
    public async Task Staff_nonowner_is_forbidden_even_after_completion_while_read_access_is_unchanged()
    {
        var s = await SampleAsync();
        var other = new Actor(s.Admin.UserId, UserRole.Staff);
        await using var context = sql.CreateContext();
        await Assert.ThrowsAsync<ForbiddenException>(() => Orders(context).CompleteAsync(other, s.Order.Id, default));
        Assert.Equal("Pending", (await Orders(context).GetAsync(other, s.Order.Id, default)).Status);
        await Orders(context).CompleteAsync(s.Admin, s.Order.Id, default);
        await Assert.ThrowsAsync<ForbiddenException>(() => Orders(context).CompleteAsync(other, s.Order.Id, default));
        await using var verify = sql.CreateContext();
        Assert.Equal(s.Admin.UserId, (await verify.Orders.SingleAsync()).CompletedBy);
        Assert.Equal(2, await verify.InventoryMovements.CountAsync());
    }
    [Fact]
    public async Task Two_completions_race_once_and_keep_the_first_successful_actor_and_timestamp()
    {
        var s = await SampleAsync();
        var gate = new LockGate();
        async Task<OrderDto> Run(Actor actor, DateTimeOffset now)
        { await using var context = sql.CreateContext(gate); return await Orders(context, now).CompleteAsync(actor, s.Order.Id, default); }
        var results = await Task.WhenAll(Run(s.Staff, Now), Run(s.Admin, Now.AddMinutes(1)));
        Assert.Equal(results[0].CompletedBy, results[1].CompletedBy); Assert.Equal(results[0].CompletedAt, results[1].CompletedAt);
        Assert.True(results[0].CompletedBy == s.Staff.UserId && results[0].CompletedAt == Now || results[0].CompletedBy == s.Admin.UserId && results[0].CompletedAt == Now.AddMinutes(1));
        Assert.Equal(1, gate.Updates);
        await using var verify = sql.CreateContext();
        Assert.Equal(0, (await verify.InventoryBalances.SingleAsync()).OnHand); Assert.Equal(2, await verify.InventoryMovements.CountAsync());
        Assert.Equal(OrderStatus.Completed, (await verify.Orders.SingleAsync()).Status);
    }
    [Fact]
    public async Task Failure_after_guarded_update_rolls_back_terminal_state_and_audit()
    {
        var s = await SampleAsync();
        byte[] before;
        await using (var capture = sql.CreateContext()) before = (await capture.Orders.SingleAsync()).RowVersion;
        await using (var failing = sql.CreateContext(new FailAfterUpdate()))
            await Assert.ThrowsAsync<InjectedFailure>(() => Orders(failing).CompleteAsync(s.Staff, s.Order.Id, default));
        await using var verify = sql.CreateContext();
        var row = await verify.Orders.SingleAsync();
        Assert.Equal(OrderStatus.Pending, row.Status); Assert.Null(row.CompletedAt); Assert.Null(row.CompletedBy); Assert.Equal(before, row.RowVersion);
        Assert.Equal(0, (await verify.InventoryBalances.SingleAsync()).OnHand); Assert.Equal(2, await verify.InventoryMovements.CountAsync());
    }
    [Fact]
    public async Task Lost_acknowledgement_commits_once_and_reconciliation_repeat_preserves_original_audit()
    {
        var s = await SampleAsync();
        var ack = new LoseAck();
        await using (var context = sql.CreateContext(ack))
        {
            var unknown = await Assert.ThrowsAsync<CommitOutcomeUnknownException>(() => Orders(context).CompleteAsync(s.Staff, s.Order.Id, default));
            Assert.Equal(s.Order.Id, unknown.OrderId); Assert.Equal(1, ack.Commits);
        }
        await using var verify = sql.CreateContext();
        var read = await Orders(verify).GetAsync(s.Admin, s.Order.Id, default);
        var repeated = await Orders(verify, Now.AddDays(1)).CompleteAsync(s.Admin, s.Order.Id, default);
        Assert.Equal(read.CompletedBy, repeated.CompletedBy); Assert.Equal(read.CompletedAt, repeated.CompletedAt);
        Assert.Equal(Now, repeated.CompletedAt); Assert.Equal(s.Staff.UserId, repeated.CompletedBy);
        Assert.Equal(0, (await verify.InventoryBalances.SingleAsync()).OnHand); Assert.Equal(2, await verify.InventoryMovements.CountAsync());
    }
    [Theory]
    [InlineData("UPDATE Orders SET Status=2")]
    [InlineData("UPDATE Orders SET CompletedBy=CreatedBy")]
    [InlineData("UPDATE Orders SET Status=3, CancelledAt=SYSUTCDATETIME()")]
    [InlineData("UPDATE Orders SET Status=2, CompletedAt=SYSUTCDATETIME(), CompletedBy=2147483647")]
    public async Task Database_rejects_inconsistent_completion_audit_or_unimplemented_cancellation(string command)
    {
        await SampleAsync();
        await using var context = sql.CreateContext();
        await Assert.ThrowsAsync<SqlException>(() => context.Database.ExecuteSqlRawAsync(command));
        await using var verify = sql.CreateContext();
        Assert.Equal(OrderStatus.Pending, (await verify.Orders.SingleAsync()).Status);
    }
    [Fact]
    public async Task Guard_rejects_completed_state_even_with_stale_tracked_entity_and_requires_transaction()
    {
        var s = await SampleAsync();
        await using var stale = sql.CreateContext();
        var tracked = await stale.Orders.SingleAsync();
        var data = new EfOrderData(stale);
        await Assert.ThrowsAsync<InvalidOperationException>(() => data.LockLifecycleAsync(s.Order.Id, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => data.TryCompleteAsync(s.Order.Id, s.Admin.UserId, Now, default));
        await using (var writer = sql.CreateContext()) await Orders(writer).CompleteAsync(s.Staff, s.Order.Id, default);
        Assert.Equal(OrderStatus.Pending, tracked.Status);
        await using (var transaction = await data.BeginTransactionAsync(default))
        {
            Assert.Equal(OrderStatus.Completed, (await data.LockLifecycleAsync(s.Order.Id, default))!.Status);
            Assert.False(await data.TryCompleteAsync(s.Order.Id, s.Admin.UserId, Now.AddDays(1), default));
        }
        var repeated = await Orders(stale).CompleteAsync(s.Admin, s.Order.Id, default);
        Assert.Equal(s.Staff.UserId, repeated.CompletedBy); Assert.Equal(Now, repeated.CompletedAt);
    }
    [Fact]
    public async Task Cancellation_restores_deleted_product_once_and_preserves_first_audit_and_source()
    {
        var s = await SampleAsync();
        await using (var context = sql.CreateContext())
        {
            await new CatalogService(new EfCatalogData(context), TimeProvider.System).DeleteProductAsync(s.Admin, s.Product, default);
            var cancelled = await Orders(context).CancelAsync(s.Staff, s.Order.Id, new("  Customer changed mind  "), default);
            Assert.Equal("Cancelled", cancelled.Status); Assert.Equal("Customer changed mind", cancelled.CancellationReason);
            Assert.Equal(s.Staff.UserId, cancelled.CancelledBy); Assert.Equal(Now, cancelled.CancelledAt); Assert.Null(cancelled.CompletedAt);
            var repeat = await Orders(context, Now.AddDays(1)).CancelAsync(s.Admin, s.Order.Id, new("Different"), default);
            Assert.Equivalent(cancelled, repeat, strict: true);
            Assert.Equal("Cancelled", Assert.Single((await Orders(context).ListAsync(s.Admin,new(){Status="cancelled"},default)).Items).Status);
            await Assert.ThrowsAsync<ConflictException>(()=>Orders(context).CompleteAsync(s.Admin,s.Order.Id,default));
        }
        await using var verify=sql.CreateContext();
        Assert.Equal(2,(await verify.InventoryBalances.SingleAsync()).OnHand);
        var returned=await verify.InventoryMovements.SingleAsync(x=>x.Type==MovementType.CancellationReturn);
        Assert.Equal(s.Order.Lines[0].Id,returned.OrderLineId);Assert.Equal(2,returned.Delta);Assert.Equal(2,returned.BalanceAfter);
        Assert.Equal(3,await verify.InventoryMovements.CountAsync());
        // The database permits Sale+Return but rejects a second return or a mismatched product source.
        verify.InventoryMovements.Add(InventoryMovement.Create(s.Product,2,4,MovementType.CancellationReturn,s.Admin.UserId,null,Now,s.Order.Lines[0].Id));
        await Assert.ThrowsAsync<DbUpdateException>(()=>verify.SaveChangesAsync());
    }
    [Fact]
    public async Task Cancellation_forbidden_and_completed_conflict_never_return_stock()
    {
        var s=await SampleAsync(); await using var context=sql.CreateContext();
        await Assert.ThrowsAsync<ForbiddenException>(()=>Orders(context).CancelAsync(new(s.Admin.UserId,UserRole.Staff),s.Order.Id,new(),default));
        await Orders(context).CompleteAsync(s.Admin,s.Order.Id,default);
        Assert.Equal("invalid_order_state",(await Assert.ThrowsAsync<ConflictException>(()=>Orders(context).CancelAsync(s.Staff,s.Order.Id,new(),default))).Code);
        await using var verify=sql.CreateContext();Assert.Equal(0,(await verify.InventoryBalances.SingleAsync()).OnHand);
        Assert.Equal(2,await verify.InventoryMovements.CountAsync());
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_races_have_one_terminal_transition_and_at_most_one_return(bool mixed)
    {
        var s=await SampleAsync();var gate=new LockGate();
        async Task<(OrderDto? Result,Exception? Error)> Run(bool complete,Actor actor)
        {
            await using var context=sql.CreateContext(gate);
            try {return(complete?await Orders(context).CompleteAsync(actor,s.Order.Id,default):await Orders(context).CancelAsync(actor,s.Order.Id,new("Race"),default),null);}
            catch(ConflictException error){return(null,error);}
        }
        var results=await Task.WhenAll(Run(false,s.Staff),Run(mixed,s.Admin));
        Assert.Equal(1,gate.Updates);
        if(mixed){Assert.Single(results,x=>x.Error is null);Assert.Single(results,x=>x.Error is ConflictException);}
        else{Assert.All(results,x=>Assert.Null(x.Error));Assert.Equal(results[0].Result!.CancelledAt,results[1].Result!.CancelledAt);Assert.Equal(results[0].Result!.CancelledBy,results[1].Result!.CancelledBy);}
        await using var verify=sql.CreateContext();var row=await verify.Orders.SingleAsync();var cancelled=row.Status==OrderStatus.Cancelled;
        Assert.Equal(cancelled?2:0,(await verify.InventoryBalances.SingleAsync()).OnHand);
        Assert.Equal(cancelled?1:0,await verify.InventoryMovements.CountAsync(x=>x.Type==MovementType.CancellationReturn));
        Assert.Equal(cancelled?3:2,await verify.InventoryMovements.CountAsync());
    }
    [Theory]
    [InlineData("stock")]
    [InlineData("movement")]
    [InlineData("overflow")]
    public async Task Multi_line_return_failure_rolls_back_transition_all_balances_and_history(string fault)
    {
        var s=await SampleAsync(true);
        if(fault=="overflow")
        {
            await using var fill=sql.CreateContext();
            await new InventoryService(new EfCatalogData(fill),new EfInventoryWriter(fill,new EfCatalogData(fill)),new EfInventoryData(fill),TimeProvider.System).AdjustAsync(s.Admin,new(s.Second,int.MaxValue,"Capacity"),default);
        }
        await using(var context=sql.CreateContext(new ReturnFault(fault)))
        {
            var writer = fault=="stock" ? new FailingReturnWriter(new EfInventoryWriter(context,new EfCatalogData(context))) : null;
            var error=await Record.ExceptionAsync(()=>Orders(context,writer:writer).CancelAsync(s.Staff,s.Order.Id,new(),default));
            if(fault=="overflow")Assert.Equal("stock_overflow",Assert.IsType<ConflictException>(error).Code);else Assert.IsType<InjectedFailure>(error);
        }
        await using var verify=sql.CreateContext();var row=await verify.Orders.SingleAsync();
        Assert.Equal(OrderStatus.Pending,row.Status);Assert.Null(row.CancelledAt);Assert.Null(row.CancelledBy);Assert.Null(row.CancellationReason);
        Assert.Equal(0,(await verify.InventoryBalances.SingleAsync(x=>x.ProductId==s.Product)).OnHand);
        Assert.Equal(fault=="overflow"?int.MaxValue:0,(await verify.InventoryBalances.SingleAsync(x=>x.ProductId==s.Second)).OnHand);
        Assert.Equal(0,await verify.InventoryMovements.CountAsync(x=>x.Type==MovementType.CancellationReturn));
    }
    [Fact]
    public async Task Cancellation_lost_commit_ack_reconciles_without_replay()
    {
        var s=await SampleAsync();var ack=new LoseAck();
        await using(var context=sql.CreateContext(ack))
            Assert.Equal(s.Order.Id,(await Assert.ThrowsAsync<CommitOutcomeUnknownException>(()=>Orders(context).CancelAsync(s.Staff,s.Order.Id,new("Original"),default))).OrderId);
        Assert.Equal(1,ack.Commits);
        await using var verify=sql.CreateContext();
        var repeat=await Orders(verify,Now.AddDays(1)).CancelAsync(s.Admin,s.Order.Id,new("Changed"),default);
        Assert.Equal("Original",repeat.CancellationReason);Assert.Equal(s.Staff.UserId,repeat.CancelledBy);Assert.Equal(Now,repeat.CancelledAt);
        Assert.Equal(2,(await verify.InventoryBalances.SingleAsync()).OnHand);Assert.Equal(1,await verify.InventoryMovements.CountAsync(x=>x.Type==MovementType.CancellationReturn));
    }
    private sealed class ReturnFault(string kind):SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data,InterceptionResult<int> result,CancellationToken ct=default)
        {
            if(kind=="movement" && data.Context!.ChangeTracker.Entries<InventoryMovement>().Any(x=>x.State==EntityState.Added && x.Entity.Type==MovementType.CancellationReturn))throw new InjectedFailure();
            return new(result);
        }
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Return_serializes_with_receipt_or_adjustment_and_preserves_ledger_chain(bool adjustment)
    {
        var s=await SampleAsync();var gate=new StockGate();
        async Task Cancel(){await using var context=sql.CreateContext(gate);await Orders(context).CancelAsync(s.Staff,s.Order.Id,new(),default);}
        async Task AddStock()
        {
            await using var context=sql.CreateContext(gate);var inventory=new InventoryService(new EfCatalogData(context),new EfInventoryWriter(context,new EfCatalogData(context)),new EfInventoryData(context),TimeProvider.System);
            if(adjustment)await inventory.AdjustAsync(s.Admin,new(s.Product,1,"Count"),default);else await inventory.ReceiveAsync(s.Admin,new(s.Product,1),default);
        }
        await Task.WhenAll(Cancel(),AddStock());await using var verify=sql.CreateContext();
        Assert.Equal(3,(await verify.InventoryBalances.SingleAsync()).OnHand);
        var balance=0;foreach(var movement in await verify.InventoryMovements.OrderBy(x=>x.Id).ToListAsync()){balance+=movement.Delta;Assert.Equal(balance,movement.BalanceAfter);}
        Assert.Equal(3,balance);Assert.Equal(1,await verify.InventoryMovements.CountAsync(x=>x.Type==MovementType.CancellationReturn));
    }
    [Fact]
    public async Task Return_source_must_match_the_original_product()
    {
        var s=await SampleAsync(true);await using var context=sql.CreateContext();var first=s.Order.Lines.Single(x=>x.ProductId==s.Product);
        context.InventoryMovements.Add(InventoryMovement.Create(s.Second,2,2,MovementType.CancellationReturn,s.Admin.UserId,null,Now,first.Id));
        await Assert.ThrowsAsync<DbUpdateException>(()=>context.SaveChangesAsync());
        await using var verify=sql.CreateContext();Assert.Equal(0,await verify.InventoryMovements.CountAsync(x=>x.Type==MovementType.CancellationReturn));
    }
    private sealed class StockGate:DbCommandInterceptor
    {
        private int arrivals;private readonly TaskCompletionSource ready=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,CommandEventData data,InterceptionResult<DbDataReader> result,CancellationToken ct=default)
        {
            if(command.CommandText.Contains("[Products] WITH (UPDLOCK",StringComparison.Ordinal)&&Interlocked.Increment(ref arrivals)<=2)
            {if(Volatile.Read(ref arrivals)==2)ready.TrySetResult();await ready.Task.WaitAsync(TimeSpan.FromSeconds(15),ct);}
            return result;
        }
    }
    private sealed class FailingReturnWriter(IInventoryWriter inner):IInventoryWriter
    {
        public async Task<InventoryMovement> ApplyAsync(StockChange change,CancellationToken ct)
        {await inner.ApplyAsync(change,ct);throw new InjectedFailure();}
    }
    private async Task<Sample> SampleAsync(bool multi=false)
    {
        await using var context = sql.CreateContext();
        var admin = new Actor(await context.UserAccounts.Where(item => item.Role == UserRole.Admin).Select(item => item.Id).SingleAsync(), UserRole.Admin);
        var staff = new Actor(await context.UserAccounts.Where(item => item.Role == UserRole.Staff).Select(item => item.Id).SingleAsync(), UserRole.Staff);
        var customer = await new CustomerService(new EfCustomerData(context), TimeProvider.System).CreateAsync(admin, new("Lifecycle customer"), default);
        var catalog = new CatalogService(new EfCatalogData(context), TimeProvider.System);
        var category = await catalog.CreateCategoryAsync(admin, new("Lifecycle"), default);
        var product = await catalog.CreateProductAsync(admin, new(category.Id, "LIFECYCLE-ITEM", "Original", 25), default);
        await new InventoryService(new EfCatalogData(context), new EfInventoryWriter(context, new EfCatalogData(context)), new EfInventoryData(context), TimeProvider.System).ReceiveAsync(admin, new(product.Id, 2), default);
        var second=0;
        if(multi)
        {
            second=(await catalog.CreateProductAsync(admin,new(category.Id,"SECOND","Second",30),default)).Id;
            await new InventoryService(new EfCatalogData(context),new EfInventoryWriter(context,new EfCatalogData(context)),new EfInventoryData(context),TimeProvider.System).ReceiveAsync(admin,new(second,2),default);
        }
        var order = await Orders(context, Now.AddHours(-1)).CreateAsync(staff, new(customer.Id, multi?[new(product.Id,2),new(second,2)]:[new(product.Id, 2)]), default);
        return new(admin, staff, customer.Id, product.Id, order,second);
    }
    private sealed record Sample(Actor Admin, Actor Staff, int Customer, int Product, OrderDto Order,int Second);
    private static OrderService Orders(OrderInventoryDbContext context, DateTimeOffset? now = null,IInventoryWriter? writer=null) => new(new EfOrderData(context), new EfCustomerData(context), new EfCatalogData(context), writer??new EfInventoryWriter(context, new EfCatalogData(context)), new Clock(now ?? Now));
    private sealed class Clock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
    private sealed class InjectedFailure : Exception;
    private sealed class FailAfterUpdate : DbCommandInterceptor
    {
        public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData data, int result, CancellationToken ct = default)
        { if(command.CommandText.StartsWith("UPDATE [Orders]", StringComparison.Ordinal)) throw new InjectedFailure(); return new(result); }
    }
    private sealed class LoseAck : DbTransactionInterceptor
    {
        public int Commits;
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData data, CancellationToken ct = default)
        { Commits++; throw new InjectedFailure(); }
    }
    private sealed class LockGate : DbCommandInterceptor
    {
        private int arrivals;
        public int Updates;
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData data, InterceptionResult<DbDataReader> result, CancellationToken ct = default)
        {
            if (command.CommandText.Contains("[Orders] WITH (UPDLOCK", StringComparison.Ordinal) && Interlocked.Increment(ref arrivals) <= 2)
            { if(Volatile.Read(ref arrivals) == 2) ready.TrySetResult(); await ready.Task.WaitAsync(TimeSpan.FromSeconds(15), ct); }
            return result;
        }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData data, InterceptionResult<int> result, CancellationToken ct = default)
        { if(command.CommandText.StartsWith("UPDATE [Orders]", StringComparison.Ordinal)) Interlocked.Increment(ref Updates); return new(result); }
    }
}
