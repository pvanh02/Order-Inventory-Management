using OrderInventory.Application.Abstractions;
using OrderInventory.Domain.Identity;

namespace OrderInventory.Application.Identity;

/// <summary>The account fields checked on every authenticated request.</summary>
public sealed record AccountState(string Role, bool IsActive, int TokenVersion);

/// <summary>
/// Short-lived cache of <see cref="AccountState"/> so token validation does not read SQL on every request.
/// Role/active changes evict the entry before and after commit. Accepted risk (user decision): if the post-commit
/// eviction itself fails while Redis keeps serving reads, a revoked token stays usable for at most <see cref="Ttl"/>.
/// </summary>
public sealed class AccountStateCache(IUserStore users, IAppCache? cache = null)
{
    public static readonly TimeSpan Ttl = TimeSpan.FromSeconds(30);
    private static string Key(int id) => $"account:{id}";

    public async Task<AccountState?> GetAsync(int id, CancellationToken cancellationToken)
    {
        if (cache is not null)
        {
            var cached = await cache.GetAsync<AccountState>(Key(id), cancellationToken);
            Common.AppMetrics.CacheLookup("accounts", cached is not null);
            if (cached is not null) return cached;
        }
        var account = await users.FindByIdAsync(id, cancellationToken);
        if (account is null) return null;
        var state = new AccountState(account.Role.ToString(), account.IsActive, account.TokenVersion);
        if (cache is not null) await cache.SetAsync(Key(id), state, Ttl, cancellationToken);
        return state;
    }

    public Task EvictAsync(int id) => cache?.RemoveAsync(Key(id), CancellationToken.None) ?? Task.CompletedTask;
}
