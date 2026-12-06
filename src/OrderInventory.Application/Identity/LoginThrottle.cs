using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;

namespace OrderInventory.Application.Identity;

/// <summary>Login rate limits: failed attempts per user name + client address, and all attempts per address.</summary>
public sealed class LoginThrottleOptions
{
    public const string SectionName = "LoginThrottle";
    public int FailuresPerUser { get; set; } = 5;
    public TimeSpan FailureWindow { get; set; } = TimeSpan.FromMinutes(15);
    public int RequestsPerAddress { get; set; } = 30;
    public TimeSpan AddressWindow { get; set; } = TimeSpan.FromMinutes(1);
}

/// <summary>
/// Applies <see cref="LoginThrottleOptions"/> through <see cref="IAttemptCounter"/>. No account lockout: limits are
/// keyed by user name and address together, so another client cannot lock a user out. If the counter store is
/// unavailable its adapter returns zero, i.e. logins fail open.
/// </summary>
public sealed class LoginThrottle(IAttemptCounter counters, LoginThrottleOptions options)
{
    private static string FailureKey(string normalizedUser, string address) => $"login:fail:{normalizedUser}:{address}";

    public async Task CheckAsync(string normalizedUser, string address, CancellationToken cancellationToken)
    {
        var addressKey = $"login:addr:{address}";
        if (await counters.IncrementAsync(addressKey, options.AddressWindow, cancellationToken) > options.RequestsPerAddress)
        {
            AppMetrics.Throttled("address");
            throw new TooManyRequestsException(await RetryAfterAsync(addressKey, options.AddressWindow, cancellationToken));
        }
        var failureKey = FailureKey(normalizedUser, address);
        if (await counters.GetAsync(failureKey, cancellationToken) >= options.FailuresPerUser)
        {
            AppMetrics.Throttled("user");
            throw new TooManyRequestsException(await RetryAfterAsync(failureKey, options.FailureWindow, cancellationToken));
        }
    }

    public Task RecordFailureAsync(string normalizedUser, string address, CancellationToken cancellationToken) =>
        counters.IncrementAsync(FailureKey(normalizedUser, address), options.FailureWindow, cancellationToken);

    public Task RecordSuccessAsync(string normalizedUser, string address, CancellationToken cancellationToken) =>
        counters.ResetAsync(FailureKey(normalizedUser, address), cancellationToken);

    private async Task<TimeSpan> RetryAfterAsync(string key, TimeSpan window, CancellationToken cancellationToken) =>
        await counters.TimeToLiveAsync(key, cancellationToken) is { } ttl && ttl > TimeSpan.Zero ? ttl : window;
}
