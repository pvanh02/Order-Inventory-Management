using OrderInventory.Application.Identity;
using OrderInventory.Application.Tests.Caching;
using OrderInventory.Domain.Identity;

namespace OrderInventory.Application.Tests.Identity;

public sealed class AccountStateCacheTests
{
    [Fact]
    public async Task Repeated_reads_hit_cache_and_role_change_is_visible_on_the_next_read()
    {
        var store = new FakeUserStore();
        var admin = UserAccount.Create("admin.one", "hash", UserRole.Admin, DateTimeOffset.UtcNow); admin.Id = 1;
        var staff = UserAccount.Create("staff.one", "hash", UserRole.Staff, DateTimeOffset.UtcNow); staff.Id = 2;
        store.Users.AddRange([admin, staff]);
        var cache = new CacheFake();
        var accounts = new AccountStateCache(store, cache);

        var before = await accounts.GetAsync(2, default);
        await accounts.GetAsync(2, default);
        Assert.Equal(1, store.Events.Count(item => item == "find-id"));

        await new UserAdministrationService(store, new FakePasswordService(), TimeProvider.System, accounts)
            .ChangeRoleAsync(new(1, UserRole.Admin), 2, new("Admin"), default);
        var after = await accounts.GetAsync(2, default);
        Assert.Equal("Staff", before!.Role);
        Assert.Equal("Admin", after!.Role);
        Assert.NotEqual(before.TokenVersion, after.TokenVersion);
    }
}
