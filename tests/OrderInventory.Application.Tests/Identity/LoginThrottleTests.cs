using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Domain.Identity;

namespace OrderInventory.Application.Tests.Identity;

public sealed class LoginThrottleTests
{
    private readonly FakeUserStore store = new();
    private readonly FakePasswordService passwords = new();
    private readonly Counters counters = new();
    private readonly string password = IdentityFixtures.Password();

    private AuthenticationService Service(LoginThrottleOptions? options = null) =>
        new(store, passwords, new FakeTokenIssuer(), new LoginThrottle(counters, options ?? new LoginThrottleOptions()));

    public LoginThrottleTests()
    {
        var account = UserAccount.Create("staff.one", passwords.Hash(password), UserRole.Staff, DateTimeOffset.UtcNow);
        account.Id = 3;
        store.Users.Add(account);
    }

    [Fact]
    public async Task Five_failures_block_even_the_correct_password_for_that_user_and_address_only()
    {
        var service = Service();
        for (var i = 0; i < 5; i++)
            await Assert.ThrowsAsync<UnauthorizedException>(() => service.LoginAsync(new("staff.one", "wrong-password-1"), "10.0.0.1", default));
        var blocked = await Assert.ThrowsAsync<TooManyRequestsException>(() => service.LoginAsync(new("STAFF.ONE", password), "10.0.0.1", default));
        Assert.True(blocked.RetryAfter > TimeSpan.Zero);
        // Another address is unaffected, so nobody can lock a user out from elsewhere.
        await service.LoginAsync(new("staff.one", password), "10.0.0.2", default);
    }

    [Fact]
    public async Task Success_resets_the_failure_count()
    {
        var service = Service();
        for (var i = 0; i < 4; i++)
            await Assert.ThrowsAsync<UnauthorizedException>(() => service.LoginAsync(new("staff.one", "wrong-password-1"), "10.0.0.1", default));
        await service.LoginAsync(new("staff.one", password), "10.0.0.1", default);
        for (var i = 0; i < 4; i++)
            await Assert.ThrowsAsync<UnauthorizedException>(() => service.LoginAsync(new("staff.one", "wrong-password-1"), "10.0.0.1", default));
        await service.LoginAsync(new("staff.one", password), "10.0.0.1", default);
    }

    [Fact]
    public async Task Address_limit_counts_every_attempt_and_skips_password_verification()
    {
        var service = Service(new() { RequestsPerAddress = 3 });
        for (var i = 0; i < 3; i++) await service.LoginAsync(new("staff.one", password), "10.0.0.9", default);
        var verified = passwords.Verifications.Count;
        await Assert.ThrowsAsync<TooManyRequestsException>(() => service.LoginAsync(new("staff.one", password), "10.0.0.9", default));
        Assert.Equal(verified, passwords.Verifications.Count);
    }

    [Fact]
    public async Task Unavailable_counter_store_fails_open()
    {
        counters.Broken = true;
        var service = Service(new() { FailuresPerUser = 1, RequestsPerAddress = 1 });
        for (var i = 0; i < 3; i++) await service.LoginAsync(new("staff.one", password), "10.0.0.1", default);
    }

    /// <summary>Counter fake; Broken mimics the Redis adapter's degraded mode (every count reads as zero).</summary>
    private sealed class Counters : IAttemptCounter
    {
        private readonly Dictionary<string, long> values = [];
        public bool Broken { get; set; }
        public Task<long> GetAsync(string key, CancellationToken ct) => Task.FromResult(Broken ? 0 : values.GetValueOrDefault(key));
        public Task<long> IncrementAsync(string key, TimeSpan window, CancellationToken ct) => Task.FromResult(Broken ? 0 : values[key] = values.GetValueOrDefault(key) + 1);
        public Task<TimeSpan?> TimeToLiveAsync(string key, CancellationToken ct) => Task.FromResult<TimeSpan?>(TimeSpan.FromMinutes(1));
        public Task ResetAsync(string key, CancellationToken ct) { values.Remove(key); return Task.CompletedTask; }
    }
}
