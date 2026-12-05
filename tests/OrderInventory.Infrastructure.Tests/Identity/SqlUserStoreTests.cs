using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Domain.Identity;
using OrderInventory.Infrastructure.Identity;
using OrderInventory.Testing;

namespace OrderInventory.Infrastructure.Tests.Identity;

[Collection(SqlServerCollection.Name)]
public sealed class SqlUserStoreTests(SqlServerFixture fixture)
{
    [Fact]
    public async Task Case_insensitive_unique_constraint_rejects_one_competing_insert()
    {
        var name = "race." + Guid.NewGuid().ToString("N");
        using var barrier = new Barrier(2);
        async Task<Exception?> InsertAsync(string userName)
        {
            await using var context = fixture.CreateContext();
            var store = new EfUserStore(context);
            var user = NewUser(userName);
            store.Add(user);
            // Preserve opposing casing at the persistence boundary to test the SQL collation as well as normalization.
            context.Entry(user).Property(account => account.NormalizedUserName).CurrentValue = userName;
            await Task.Run(() => barrier.SignalAndWait(TimeSpan.FromSeconds(15)));
            return await Record.ExceptionAsync(() => store.SaveChangesAsync(default));
        }

        var results = await Task.WhenAll(InsertAsync(name.ToLowerInvariant()), InsertAsync(name.ToUpperInvariant()));
        Assert.Single(results, r => r is null);
        Assert.Equal("duplicate_username", Assert.IsType<ConflictException>(Assert.Single(results, r => r is not null)).Code);
        await using var verify = fixture.CreateContext();
        Assert.Equal(1, await verify.UserAccounts.CountAsync(u => u.NormalizedUserName == name.ToUpperInvariant()));
    }

    [Fact]
    public async Task Disposed_uncommitted_transaction_rolls_back_saved_account()
    {
        var name = "rollback." + Guid.NewGuid().ToString("N");
        await using (var context = fixture.CreateContext())
        {
            var store = new EfUserStore(context);
            await using var transaction = await store.BeginTransactionAsync(default);
            store.Add(NewUser(name));
            await store.SaveChangesAsync(default);
        }
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.UserAccounts.AnyAsync(u => u.NormalizedUserName == name.ToUpperInvariant()));
    }

    [Fact]
    public async Task Stale_rowversion_cannot_overwrite_newer_account_state()
    {
        var name = "rowversion." + Guid.NewGuid().ToString("N");
        await using var setup = fixture.CreateContext();
        var user = NewUser(name);
        setup.UserAccounts.Add(user);
        await setup.SaveChangesAsync();
        await using var first = fixture.CreateContext();
        await using var second = fixture.CreateContext();
        var firstStore = new EfUserStore(first);
        var secondStore = new EfUserStore(second);
        var firstUser = (await firstStore.FindByIdAsync(user.Id, default))!;
        var staleUser = (await secondStore.FindByIdAsync(user.Id, default))!;
        firstUser.SetActive(false);
        await firstStore.SaveChangesAsync(default);
        staleUser.ChangeRole(UserRole.Admin);

        var error = await Assert.ThrowsAsync<ConflictException>(() => secondStore.SaveChangesAsync(default));

        Assert.Equal("write_conflict", error.Code);
        await using var verify = fixture.CreateContext();
        var saved = await verify.UserAccounts.SingleAsync(u => u.Id == user.Id);
        Assert.False(saved.IsActive);
        Assert.Equal(UserRole.Staff, saved.Role);
    }

    [Fact]
    public async Task Filtered_count_matches_stable_paginated_results_and_search_is_literal()
    {
        var prefix = "query." + Guid.NewGuid().ToString("N");
        await using var context = fixture.CreateContext();
        context.UserAccounts.AddRange(NewUser(prefix + "a"), NewUser(prefix + "b"), NewUser(prefix + "c"));
        await context.SaveChangesAsync();
        var store = new EfUserStore(context);
        var query = new UserListQuery { Search = prefix, Role = "Staff", IsActive = true, Sort = "-userName", PageSize = 2 };

        var page = await store.ListAsync(query, default);

        Assert.Equal(3, await store.CountAsync(query, default));
        Assert.Equal(new[] { prefix + "c", prefix + "b" }, page.Select(u => u.UserName));
        Assert.Empty(await store.ListAsync(query with { Search = "' OR 1=1 --" }, default));
        Assert.Empty(await store.ListAsync(query with { Page = int.MaxValue, PageSize = 100 }, default));
    }

    private static UserAccount NewUser(string name) =>
        UserAccount.Create(name, "opaque-test-hash", UserRole.Staff, DateTimeOffset.UtcNow);

    [Fact]
    public async Task Role_check_constraint_is_enforced_and_unrelated_sql_errors_are_not_relabelled()
    {
        await using var context = fixture.CreateContext();
        var user = NewUser("rolecheck." + Guid.NewGuid().ToString("N"));
        var store = new EfUserStore(context);
        store.Add(user);
        context.Entry(user).Property(account => account.Role).CurrentValue = (UserRole)99;

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => store.SaveChangesAsync(default));

        Assert.Equal(547, Assert.IsType<SqlException>(error.InnerException).Number);
    }

    [Fact]
    public async Task Preauthenticated_tracked_account_is_reloaded_before_a_noop_decision()
    {
        var name = "preauth." + Guid.NewGuid().ToString("N");
        int userId;
        await using (var setup = fixture.CreateContext())
        {
            var user = UserAccount.Create(name, "opaque-test-hash", UserRole.Admin, DateTimeOffset.UtcNow);
            setup.UserAccounts.Add(user);
            await setup.SaveChangesAsync();
            userId = user.Id;
        }
        await using var requestContext = fixture.CreateContext();
        var requestStore = new EfUserStore(requestContext);
        var preauthenticatedUser = (await requestStore.FindByIdAsync(userId, default))!;
        Assert.True(preauthenticatedUser.IsActive);
        await using (var concurrent = fixture.CreateContext())
        {
            var changed = await concurrent.UserAccounts.SingleAsync(user => user.Id == userId);
            changed.SetActive(false);
            await concurrent.SaveChangesAsync();
        }
        var service = new UserAdministrationService(requestStore, new PasswordService(), TimeProvider.System);

        await service.SetActiveAsync(new Actor(userId, UserRole.Admin), userId, new SetActiveRequest(true), default);

        await using var verify = fixture.CreateContext();
        var saved = await verify.UserAccounts.SingleAsync(user => user.Id == userId);
        Assert.True(saved.IsActive);
        Assert.Equal(3, saved.TokenVersion);
    }
}
