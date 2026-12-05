using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using OrderInventory.Domain.Identity;
using OrderInventory.Infrastructure.Configuration;
using OrderInventory.Infrastructure.Identity;
using OrderInventory.Infrastructure.Persistence;
using OrderInventory.Testing;

namespace OrderInventory.Infrastructure.Tests.Identity;

public sealed class SqlBootstrapTests
{
    [Fact]
    public async Task Restart_skips_completed_identity_unit_and_preserves_changed_account()
    {
        var fixture = new SqlServerFixture();
        await fixture.InitializeAsync();
        try
        {
            await fixture.SeedAsync();
            string originalHash;
            await using (var context = fixture.CreateContext())
            {
                var staff = await context.UserAccounts.SingleAsync(u => u.Role == UserRole.Staff);
                originalHash = staff.PasswordHash;
                staff.ChangeRole(UserRole.Admin);
                staff.SetActive(false);
                await context.SaveChangesAsync();
            }
            await fixture.SeedAsync();
            await using var verify = fixture.CreateContext();
            Assert.Equal(2, await verify.UserAccounts.CountAsync());
            Assert.Equal(1, await verify.SeedHistory.CountAsync());
            var changed = await verify.UserAccounts.SingleAsync(u => u.NormalizedUserName == "BOOTSTRAP.STAFF");
            Assert.False(changed.IsActive);
            Assert.Equal(UserRole.Admin, changed.Role);
            Assert.True(string.Equals(originalHash, changed.PasswordHash, StringComparison.Ordinal), "Restart must preserve the password hash.");
        }
        finally { await fixture.DisposeAsync(); }
    }

    [Fact]
    public async Task Failure_after_seed_save_rolls_back_accounts_and_marker_then_restart_succeeds()
    {
        var fixture = new SqlServerFixture();
        await fixture.InitializeAsync();
        try
        {
            await using (var context = fixture.CreateContext(new FailAfterSave()))
                await Assert.ThrowsAsync<InjectedFailure>(() => CreateSeeder(context, fixture).SeedAsync());
            await using (var verify = fixture.CreateContext())
            {
                Assert.Empty(await verify.UserAccounts.ToListAsync());
                Assert.Empty(await verify.SeedHistory.ToListAsync());
            }
            await fixture.SeedAsync();
            await using var restarted = fixture.CreateContext();
            Assert.Equal(2, await restarted.UserAccounts.CountAsync());
            Assert.Equal(1, await restarted.SeedHistory.CountAsync());
        }
        finally { await fixture.DisposeAsync(); }
    }

    [Fact]
    public async Task Lost_commit_acknowledgment_is_safe_to_restart_without_resetting_accounts()
    {
        var fixture = new SqlServerFixture();
        await fixture.InitializeAsync();
        try
        {
            await using (var context = fixture.CreateContext(new LoseCommitAcknowledgment()))
                await Assert.ThrowsAsync<InjectedFailure>(() => CreateSeeder(context, fixture).SeedAsync());
            await using var before = fixture.CreateContext();
            var hashes = await before.UserAccounts.OrderBy(u => u.Id).Select(u => u.PasswordHash).ToArrayAsync();
            await fixture.SeedAsync();
            await using var after = fixture.CreateContext();
            Assert.Equal(2, await after.UserAccounts.CountAsync());
            Assert.Equal(1, await after.SeedHistory.CountAsync());
            var afterHashes = await after.UserAccounts.OrderBy(u => u.Id).Select(u => u.PasswordHash).ToArrayAsync();
            Assert.True(hashes.SequenceEqual(afterHashes), "Restart must preserve every account credential.");
        }
        finally { await fixture.DisposeAsync(); }
    }

    private static BootstrapSeeder CreateSeeder(OrderInventoryDbContext context, SqlServerFixture fixture) =>
        new(context, new PasswordService(), TimeProvider.System,
            Options.Create(fixture.Configuration.GetSection(BootstrapOptions.SectionName).Get<BootstrapOptions>()!));

    [Fact]
    public async Task Conflicting_existing_login_aborts_the_unit_without_overwriting_account_or_marker()
    {
        var fixture = new SqlServerFixture();
        await fixture.InitializeAsync();
        try
        {
            var originalPassword = SqlServerFixture.RandomPassword();
            var passwords = new PasswordService();
            await using (var setup = fixture.CreateContext())
            {
                setup.UserAccounts.Add(UserAccount.Create("bootstrap.admin", passwords.Hash(originalPassword), UserRole.Staff, DateTimeOffset.UtcNow));
                await setup.SaveChangesAsync();
            }
            await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.SeedAsync());
            await using var verify = fixture.CreateContext();
            var existing = Assert.Single(await verify.UserAccounts.ToListAsync());
            Assert.Equal(UserRole.Staff, existing.Role);
            Assert.True(passwords.Verify(existing.PasswordHash, originalPassword));
            Assert.Empty(await verify.SeedHistory.ToListAsync());
        }
        finally { await fixture.DisposeAsync(); }
    }

    private sealed class InjectedFailure : Exception;
    private sealed class FailAfterSave : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result,
            CancellationToken cancellationToken = default) => throw new InjectedFailure();
    }
    private sealed class LoseCommitAcknowledgment : DbTransactionInterceptor
    {
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default) => throw new InjectedFailure();
    }
}
