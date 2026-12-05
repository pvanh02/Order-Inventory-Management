using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Domain.Identity;
using OrderInventory.Infrastructure.Identity;
using OrderInventory.Testing;

namespace OrderInventory.Infrastructure.Tests.Identity;

public sealed class SqlLastAdminTests
{
    [Fact]
    public async Task Concurrent_admin_disables_leave_one_active_admin_and_translate_deadlock()
    {
        var fixture = new SqlServerFixture();
        await fixture.InitializeAsync();
        try
        {
            int firstId;
            int secondId;
            await using (var setup = fixture.CreateContext())
            {
                var first = UserAccount.Create("first.admin", "opaque-test-hash", UserRole.Admin, DateTimeOffset.UtcNow);
                var second = UserAccount.Create("second.admin", "opaque-test-hash", UserRole.Admin, DateTimeOffset.UtcNow);
                setup.UserAccounts.AddRange(first, second);
                await setup.SaveChangesAsync();
                firstId = first.Id;
                secondId = second.Id;
            }
            var gate = new BothCountsComplete();
            async Task<Exception?> DisableAsync(int id)
            {
                await using var context = fixture.CreateContext(gate);
                var service = new UserAdministrationService(new EfUserStore(context), new PasswordService(), TimeProvider.System);
                return await Record.ExceptionAsync(() => service.SetActiveAsync(new Actor(id, UserRole.Admin), id,
                    new SetActiveRequest(false), default));
            }

            var outcomes = await Task.WhenAll(DisableAsync(firstId), DisableAsync(secondId));

            Assert.Single(outcomes, result => result is null);
            var failure = Assert.Single(outcomes, result => result is not null);
            Assert.Equal("write_conflict", Assert.IsType<ConflictException>(failure).Code);
            await using var verify = fixture.CreateContext();
            Assert.Equal(1, await verify.UserAccounts.CountAsync(user => user.Role == UserRole.Admin && user.IsActive));
            Assert.Equal(1, await verify.UserAccounts.CountAsync(user => !user.IsActive && user.TokenVersion == 2));
        }
        finally { await fixture.DisposeAsync(); }
    }

    private sealed class BothCountsComplete : DbCommandInterceptor
    {
        private int _arrivals;
        private readonly TaskCompletionSource _bothArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("COUNT(*)", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref _arrivals) == 2) _bothArrived.TrySetResult();
                await _bothArrived.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            }
            return result;
        }
    }
}
