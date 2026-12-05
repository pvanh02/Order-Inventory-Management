using OrderInventory.Domain.Identity;

namespace OrderInventory.Application.Tests.Identity;

public sealed class UserAccountTests
{
    [Fact]
    public void Create_normalizes_the_login_and_activates_the_account()
    {
        var now = DateTimeOffset.UtcNow;
        var account = UserAccount.Create("  Staff.One  ", Guid.NewGuid().ToString(), UserRole.Staff, now);

        Assert.Equal("Staff.One", account.UserName);
        Assert.Equal("STAFF.ONE", account.NormalizedUserName);
        Assert.True(account.IsActive);
        Assert.Equal(1, account.TokenVersion);
        Assert.Equal(now, account.CreatedAt);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void Create_rejects_undefined_roles(int role)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            UserAccount.Create("staff", Guid.NewGuid().ToString(), (UserRole)role, DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("ab")]
    [InlineData("some user")]
    [InlineData("éclair")]
    public void Create_rejects_invalid_user_names(string userName)
    {
        Assert.Throws<ArgumentException>(() =>
            UserAccount.Create(userName, Guid.NewGuid().ToString(), UserRole.Staff, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Create_rejects_empty_hashes()
    {
        Assert.Throws<ArgumentException>(() =>
            UserAccount.Create("staff", " ", UserRole.Staff, DateTimeOffset.UtcNow));
    }

    [Fact]
    public void Role_and_active_changes_invalidate_tokens_exactly_once_per_change()
    {
        var account = UserAccount.Create("staff", Guid.NewGuid().ToString(), UserRole.Staff, DateTimeOffset.UtcNow);
        account.ChangeRole(UserRole.Staff);
        account.SetActive(true);
        Assert.Equal(1, account.TokenVersion);

        account.ChangeRole(UserRole.Admin);
        Assert.Equal(2, account.TokenVersion);
        account.SetActive(false);
        Assert.Equal(3, account.TokenVersion);
        account.ChangeRole(UserRole.Admin);
        account.SetActive(false);
        Assert.Equal(3, account.TokenVersion);
    }
}
