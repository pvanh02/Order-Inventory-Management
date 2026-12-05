using System.Security.Cryptography;
using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Domain.Identity;

namespace OrderInventory.Application.Tests.Identity;

internal static class IdentityFixtures
{
    public static string Password(int length = 32) => Convert.ToHexString(RandomNumberGenerator.GetBytes(64))[..length];

    public static UserAccount Account(FakePasswordService passwords, int id, UserRole role = UserRole.Staff, bool active = true)
    {
        var user = UserAccount.Create($"user.{id}", passwords.Hash(Password()), role, DateTimeOffset.UtcNow);
        user.Id = id;
        user.SetActive(active);
        return user;
    }
}

// These doubles isolate service decisions. They do not prove SQL locking or rollback.
internal sealed class FakeUserStore : IUserStore
{
    public List<UserAccount> Users { get; } = [];
    public List<string> Events { get; } = [];
    public Exception? SaveFailure { get; set; }
    public UserListQuery? LastListQuery { get; private set; }
    public IReadOnlyList<UserAccount>? ListResult { get; set; }
    public int? TotalCount { get; set; }

    public Task<UserAccount?> FindByIdAsync(int id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Events.Add("find-id");
        return Task.FromResult(Users.SingleOrDefault(user => user.Id == id));
    }

    public Task<UserAccount?> FindByUserNameAsync(string normalizedUserName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Events.Add("find-name");
        return Task.FromResult(Users.SingleOrDefault(user => user.NormalizedUserName == normalizedUserName));
    }

    public Task<IReadOnlyList<UserAccount>> ListAsync(UserListQuery query, CancellationToken cancellationToken)
    {
        LastListQuery = query;
        Events.Add("list");
        return Task.FromResult(ListResult ?? Users.ToArray());
    }

    public Task<int> CountAsync(UserListQuery query, CancellationToken cancellationToken)
    {
        Events.Add("count");
        return Task.FromResult(TotalCount ?? Users.Count);
    }

    public Task<int> CountActiveAdminsAsync(CancellationToken cancellationToken)
    {
        Events.Add("count-admins");
        return Task.FromResult(Users.Count(user => user.IsActive && user.Role == UserRole.Admin));
    }

    public void Add(UserAccount user)
    {
        Events.Add("add");
        user.Id = Users.Count == 0 ? 1 : Users.Max(existing => existing.Id) + 1;
        Users.Add(user);
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        Events.Add("save");
        return SaveFailure is null ? Task.CompletedTask : Task.FromException(SaveFailure);
    }

    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    {
        Events.Add("begin");
        return Task.FromResult<IUnitOfWorkTransaction>(new FakeTransaction(Events));
    }

    private sealed class FakeTransaction(List<string> events) : IUnitOfWorkTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken)
        {
            events.Add("commit");
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            events.Add("dispose");
            return ValueTask.CompletedTask;
        }
    }
}

internal sealed class FakePasswordService : IPasswordService
{
    private readonly Dictionary<string, string> hashes = [];
    public List<(string Hash, string Password)> Verifications { get; } = [];

    public string Hash(string password)
    {
        var hash = Guid.NewGuid().ToString("N");
        hashes.Add(hash, password);
        return hash;
    }

    public bool Verify(string hash, string password)
    {
        Verifications.Add((hash, password));
        return hashes.TryGetValue(hash, out var original) && original == password;
    }
}

internal sealed class FakeTokenIssuer : ITokenIssuer
{
    public List<int> IssuedTo { get; } = [];
    public TokenResult Result { get; } = new(Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow.AddMinutes(30));

    public TokenResult Issue(UserAccount user)
    {
        IssuedTo.Add(user.Id);
        return Result;
    }
}

internal sealed class FixedTimeProvider : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 11, 3, 9, 30, 0, TimeSpan.Zero);
}
