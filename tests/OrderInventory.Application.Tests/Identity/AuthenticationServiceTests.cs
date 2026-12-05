using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Domain.Identity;

namespace OrderInventory.Application.Tests.Identity;

public sealed class AuthenticationServiceTests
{
    [Fact]
    public async Task Valid_credentials_return_token_and_server_account_role()
    {
        var store = new FakeUserStore();
        var passwords = new FakePasswordService();
        var tokens = new FakeTokenIssuer();
        var password = IdentityFixtures.Password();
        var account = UserAccount.Create("Admin.One", passwords.Hash(password), UserRole.Admin, DateTimeOffset.UtcNow);
        account.Id = 7;
        store.Users.Add(account);
        var service = new AuthenticationService(store, passwords, tokens);

        var result = await service.LoginAsync(new("  aDmIn.OnE  ", password), default);

        Assert.Equal(tokens.Result.AccessToken, result.AccessToken);
        Assert.Equal(tokens.Result.ExpiresAt, result.ExpiresAt);
        Assert.Equal("Bearer", result.TokenType);
        Assert.Equal(7, result.User.Id);
        Assert.Equal("Admin", result.User.Role);
        Assert.Equal("Admin.One", result.User.UserName);
        Assert.Equal([7], tokens.IssuedTo);
    }

    [Theory]
    [InlineData("wrong")]
    [InlineData("unknown")]
    [InlineData("inactive")]
    public async Task Invalid_credentials_use_one_generic_error_and_never_issue_a_token(string reason)
    {
        var store = new FakeUserStore();
        var passwords = new FakePasswordService();
        var tokens = new FakeTokenIssuer();
        var password = IdentityFixtures.Password();
        var account = UserAccount.Create("known.user", passwords.Hash(password), UserRole.Staff, DateTimeOffset.UtcNow);
        if (reason == "inactive") account.SetActive(false);
        store.Users.Add(account);
        var service = new AuthenticationService(store, passwords, tokens);

        var failure = await Assert.ThrowsAsync<UnauthorizedException>(() => service.LoginAsync(
            new(reason == "unknown" ? "unknown.user" : "known.user", reason == "wrong" ? IdentityFixtures.Password() : password), default));

        Assert.Equal("unauthorized", failure.Code);
        Assert.Equal("The user name or password is incorrect.", failure.Message);
        Assert.Empty(tokens.IssuedTo);
        Assert.Single(passwords.Verifications);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(129)]
    public async Task Invalid_password_lengths_are_rejected_without_reading_users(int length)
    {
        var store = new FakeUserStore();
        var service = new AuthenticationService(store, new FakePasswordService(), new FakeTokenIssuer());
        var password = length <= 128 ? IdentityFixtures.Password(length) : IdentityFixtures.Password() + new string('a', length - 32);

        var failure = await Assert.ThrowsAsync<ValidationException>(() => service.LoginAsync(new("known.user", password), default));

        Assert.Contains("password", failure.Errors.Keys);
        Assert.Empty(store.Events);
        Assert.DoesNotContain(password, failure.ToString());
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("invalid user")]
    [InlineData("éclair")]
    public async Task Invalid_user_names_are_rejected_before_lookup(string userName)
    {
        var store = new FakeUserStore();
        var service = new AuthenticationService(store, new FakePasswordService(), new FakeTokenIssuer());

        var failure = await Assert.ThrowsAsync<ValidationException>(() => service.LoginAsync(new(userName, IdentityFixtures.Password()), default));

        Assert.Contains("userName", failure.Errors.Keys);
        Assert.Empty(store.Events);
    }
}
