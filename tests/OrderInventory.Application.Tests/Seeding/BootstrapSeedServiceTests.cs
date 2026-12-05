using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Seeding;
using OrderInventory.Application.Tests.Identity;

namespace OrderInventory.Application.Tests.Seeding;

public sealed class BootstrapSeedServiceTests
{
    private readonly FakeUserStore users = new();
    private readonly FakePasswordService passwords = new();
    private readonly FixedTimeProvider clock = new();
    private static BootstrapAccounts Accounts() => new("bootstrap.admin", IdentityFixtures.Password(),
        "bootstrap.staff", IdentityFixtures.Password());

    [Fact]
    public async Task Seed_creates_roles_and_marker_before_the_single_owner_commits()
    {
        var history = new FakeHistory(users.Events);
        await new BootstrapSeedService(users, history, passwords, clock).SeedAsync(Accounts());
        Assert.Equal(2, users.Users.Count);
        Assert.Equal(1, users.Users.Count(x => x.Role == Domain.Identity.UserRole.Admin));
        Assert.Equal(1, users.Users.Count(x => x.Role == Domain.Identity.UserRole.Staff));
        Assert.Equal(1, users.Events.Count(x => x == "begin"));
        Assert.Equal(1, users.Events.Count(x => x == "commit"));
        Assert.True(users.Events.IndexOf("marker") < users.Events.IndexOf("save"));
        Assert.True(users.Events.IndexOf("save") < users.Events.IndexOf("commit"));
    }

    [Fact]
    public async Task Existing_marker_skips_mutations_and_does_not_require_old_credentials_again()
    {
        var history = new FakeHistory(users.Events) { Exists = true };
        await new BootstrapSeedService(users, history, passwords, clock)
            .SeedAsync(new BootstrapAccounts("", "", "", ""));
        Assert.Empty(users.Users);
        Assert.DoesNotContain("add", users.Events);
        Assert.DoesNotContain("marker", users.Events);
        Assert.DoesNotContain("save", users.Events);
    }

    [Fact]
    public async Task Invalid_bootstrap_names_do_not_write_or_commit()
    {
        var accounts = Accounts();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new BootstrapSeedService(users, new FakeHistory(users.Events), passwords, clock)
                .SeedAsync(accounts with { StaffLogin = accounts.AdminLogin.ToUpperInvariant() }));
        Assert.DoesNotContain("add", users.Events);
        Assert.DoesNotContain("save", users.Events);
        Assert.DoesNotContain("commit", users.Events);
    }

    [Fact]
    public async Task Save_failure_disposes_transaction_without_commit()
    {
        users.SaveFailure = new InvalidOperationException("Injected persistence failure.");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new BootstrapSeedService(users, new FakeHistory(users.Events), passwords, clock).SeedAsync(Accounts()));
        Assert.DoesNotContain("commit", users.Events);
        Assert.Contains("dispose", users.Events);
    }

    private sealed class FakeHistory(List<string> events) : ISeedHistoryStore
    {
        public bool Exists { get; init; }
        public Task<bool> ExistsAsync(string seedVersion, string seedUnitKey, CancellationToken cancellationToken)
        {
            events.Add("check-marker");
            return Task.FromResult(Exists);
        }
        public void Add(string seedVersion, string seedUnitKey, DateTimeOffset completedAt) => events.Add("marker");
    }
}
