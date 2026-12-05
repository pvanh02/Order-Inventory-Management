using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OrderInventory.Application.Common;
using OrderInventory.Application.Customers;
using OrderInventory.Application.Identity;
using OrderInventory.Domain.Customers;
using OrderInventory.Domain.Identity;
using OrderInventory.Infrastructure.Persistence;
using OrderInventory.Testing;

namespace OrderInventory.Infrastructure.Tests.Customers;

[Collection(SqlServerCollection.Name)]
public sealed class SqlCustomerTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task Profile_and_audit_are_persisted_with_server_actor_and_no_op_does_not_add_history()
    {
        var actor = await ActorAsync();
        await using var context = fixture.CreateContext();
        var service = Service(context);
        var created = await service.CreateAsync(actor, new(" Customer ", " 0900123456 ", " customer@example.test ", " Test address "), default);
        await service.UpdateAsync(actor, created.Id, new(" Customer ", " 0900123456 ", " customer@example.test ", " Test address "), default);
        await service.UpdateAsync(actor, created.Id, new("Changed", "0900123456", "customer@example.test", "Test address"), default);
        await using var verify = fixture.CreateContext();
        Assert.Equal("Changed", (await verify.Customers.SingleAsync(item => item.Id == created.Id)).Name);
        var entries = await verify.CustomerAuditEntries.Where(item => item.CustomerId == created.Id).OrderBy(item => item.Id).ToListAsync();
        Assert.Equal(new[] { CustomerAuditAction.Created, CustomerAuditAction.Updated }, entries.Select(item => item.Action));
        Assert.All(entries, item => Assert.Equal(actor.UserId, item.ActorId));
        Assert.Equal("name", entries[1].ChangedFields);
        Assert.All(entries, item => Assert.All(item.ChangedFields.Split(','), field => Assert.Contains(field, new[] { "name", "phone", "email", "address", "isDeleted" })));
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    [InlineData("delete")]
    public async Task Audit_insert_failure_rolls_back_the_entire_customer_mutation(string operation)
    {
        var actor = await ActorAsync();
        var unique = Guid.NewGuid().ToString("N");
        int id = 0;
        if (operation != "create")
        {
            await using var setup = fixture.CreateContext();
            id = (await Service(setup).CreateAsync(actor, new(unique), default)).Id;
        }
        await using (var failing = fixture.CreateContext(new FailAuditSave()))
        {
            var service = Service(failing);
            await Assert.ThrowsAsync<InjectedFailure>(() => operation switch
            {
                "create" => service.CreateAsync(actor, new(unique), default),
                "update" => service.UpdateAsync(actor, id, new("Changed"), default),
                _ => service.DeleteAsync(actor, id, default)
            });
        }
        await using var verify = fixture.CreateContext();
        if (operation == "create") Assert.False(await verify.Customers.AnyAsync(item => item.Name == unique));
        else
        {
            var customer = await verify.Customers.SingleAsync(item => item.Id == id);
            Assert.Equal(unique, customer.Name);
            Assert.False(customer.IsDeleted);
            Assert.Equal(1, await verify.CustomerAuditEntries.CountAsync(item => item.CustomerId == id));
        }
    }

    [Fact]
    public async Task Paging_search_and_ties_execute_on_sql_and_contact_fields_are_not_unique()
    {
        var actor = await ActorAsync();
        var unique = Guid.NewGuid().ToString("N");
        await using var context = fixture.CreateContext();
        var service = Service(context);
        var first = await service.CreateAsync(actor, new(unique, unique, unique + "@example.test"), default);
        var second = await service.CreateAsync(actor, new(unique, unique, unique + "@example.test"), default);
        var third = await service.CreateAsync(actor, new(unique, unique, unique + "@example.test"), default);
        var page = await service.ListAsync(actor, new() { Search = unique, Sort = "name", Page = 2, PageSize = 1 }, default);
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(second.Id, Assert.Single(page.Items).Id);
        var byEmail = await service.ListAsync(actor, new() { Search = unique + "@example.test", Sort = "-id" }, default);
        Assert.Equal(new[] { third.Id, second.Id, first.Id }, byEmail.Items.Select(item => item.Id));
        var empty = await service.ListAsync(actor, new() { Search = unique, Page = int.MaxValue }, default);
        Assert.Equal(3, empty.TotalCount);
        Assert.Empty(empty.Items);
        await service.DeleteAsync(actor, second.Id, default);
        Assert.Equal(2, (await service.ListAsync(actor, new() { Search = unique }, default)).TotalCount);
    }

    [Fact]
    public async Task Deleted_customer_is_retained_with_history_and_history_paging_has_a_stable_id_tie_breaker()
    {
        var actor = await ActorAsync();
        await using var context = fixture.CreateContext();
        var service = new CustomerService(new EfCustomerData(context), new FrozenClock());
        var first = await service.CreateAsync(actor, new("First"), default);
        var other = await service.CreateAsync(actor, new("Other"), default);
        await service.UpdateAsync(actor, first.Id, new("Renamed"), default);
        await service.DeleteAsync(actor, first.Id, default);
        await service.DeleteAsync(actor, first.Id, default);
        var page = await service.HistoryAsync(actor, first.Id, new() { Page = 2, PageSize = 1 }, default);
        Assert.Equal(3, page.TotalCount);
        Assert.Equal("Updated", Assert.Single(page.Items).Action);
        Assert.Equal(1, (await service.HistoryAsync(actor, other.Id, new(), default)).TotalCount);
        var deep = await service.HistoryAsync(actor, first.Id, new() { Page = int.MaxValue }, default);
        Assert.Equal(3, deep.TotalCount);
        Assert.Empty(deep.Items);
        await using var verify = fixture.CreateContext();
        Assert.True((await verify.Customers.SingleAsync(item => item.Id == first.Id)).IsDeleted);
        await Assert.ThrowsAsync<NotFoundException>(() => Service(verify).GetAsync(actor, first.Id, default));
    }

    [Fact]
    public async Task Concurrent_update_and_delete_cannot_revive_a_customer_or_lose_deletion_history()
    {
        var actor = await ActorAsync();
        int id;
        await using (var setup = fixture.CreateContext()) id = (await Service(setup).CreateAsync(actor, new("Race"), default)).Id;
        var gate = new BeforeCustomerLock();
        async Task<Exception?> UpdateAsync()
        {
            await using var context = fixture.CreateContext(gate);
            return await Record.ExceptionAsync(() => Service(context).UpdateAsync(actor, id, new("Updated"), default));
        }
        async Task DeleteAsync()
        {
            await using var context = fixture.CreateContext(gate);
            await Service(context).DeleteAsync(actor, id, default);
        }
        var update = UpdateAsync();
        await Task.WhenAll(update, DeleteAsync());
        var updateError = await update;
        Assert.True(updateError is null or NotFoundException);
        await using var verify = fixture.CreateContext();
        Assert.True((await verify.Customers.SingleAsync(item => item.Id == id)).IsDeleted);
        var history = await verify.CustomerAuditEntries.Where(item => item.CustomerId == id).ToListAsync();
        Assert.Single(history, item => item.Action == CustomerAuditAction.Deleted);
        Assert.Equal(updateError is null ? 3 : 2, history.Count);
    }

    [Fact]
    public async Task Pretracked_customer_is_reloaded_under_lock_before_update()
    {
        var actor = await ActorAsync();
        await using var stale = fixture.CreateContext();
        var created = await Service(stale).CreateAsync(actor, new("Original"), default);
        await using (var concurrent = fixture.CreateContext()) await Service(concurrent).DeleteAsync(actor, created.Id, default);
        await Assert.ThrowsAsync<NotFoundException>(() => Service(stale).UpdateAsync(actor, created.Id, new("Revived"), default));
        await using var verify = fixture.CreateContext();
        Assert.True((await verify.Customers.SingleAsync(item => item.Id == created.Id)).IsDeleted);
        Assert.Equal(2, await verify.CustomerAuditEntries.CountAsync(item => item.CustomerId == created.Id));
    }

    [Fact]
    public async Task Adapter_refuses_writes_without_an_owner_transaction()
    {
        await using var context = fixture.CreateContext();
        var data = new EfCustomerData(context);
        Assert.Throws<InvalidOperationException>(() => data.Add(Customer.Create("Unowned", null, null, null, DateTimeOffset.UtcNow)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => data.SaveChangesAsync(default));
    }

    private async Task<Actor> ActorAsync()
    {
        await fixture.SeedAsync();
        await using var context = fixture.CreateContext();
        return new(await context.UserAccounts.Where(item => item.NormalizedUserName == "BOOTSTRAP.ADMIN").Select(item => item.Id).SingleAsync(), UserRole.Admin);
    }
    private static CustomerService Service(OrderInventoryDbContext context) => new(new EfCustomerData(context), TimeProvider.System);
    private sealed class FrozenClock : TimeProvider { public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch; }
    private sealed class InjectedFailure : Exception;
    private sealed class FailAuditSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<CustomerAuditEntry>().Any(entry => entry.State == EntityState.Added)) throw new InjectedFailure();
            return new(result);
        }
    }
    private sealed class BeforeCustomerLock : DbCommandInterceptor
    {
        private int arrivals;
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("[Customers] WITH (UPDLOCK", StringComparison.Ordinal) && Interlocked.Increment(ref arrivals) <= 2)
            {
                if (Volatile.Read(ref arrivals) == 2) ready.TrySetResult();
                await ready.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }
            return result;
        }
    }
}
