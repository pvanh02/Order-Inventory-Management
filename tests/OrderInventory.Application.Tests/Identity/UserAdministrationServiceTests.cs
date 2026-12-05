using System.Text.Json;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Domain.Identity;

namespace OrderInventory.Application.Tests.Identity;

public sealed class UserAdministrationServiceTests
{
    private static readonly Actor Admin = new(1, UserRole.Admin);
    private readonly FakeUserStore store = new();
    private readonly FakePasswordService passwords = new();
    private readonly FixedTimeProvider clock = new();
    private UserAdministrationService Service => new(store, passwords, clock);

    [Theory]
    [InlineData("list")]
    [InlineData("get")]
    [InlineData("create")]
    [InlineData("role")]
    [InlineData("active")]
    public async Task Staff_cannot_read_or_mutate_user_administration(string operation)
    {
        var actor = new Actor(2, UserRole.Staff);

        await Assert.ThrowsAsync<ForbiddenException>(() => Invoke(operation, actor));

        Assert.Empty(store.Events);
        Assert.Empty(store.Users);
    }

    [Fact]
    public async Task List_returns_a_dto_page_and_total_from_the_same_validated_query()
    {
        store.ListResult = [IdentityFixtures.Account(passwords, 9)];
        store.TotalCount = 25;
        var query = new UserListQuery { Page = 2, PageSize = 5, Role = "sTaFf", Search = " user ", Sort = "-createdAt", IsActive = true };

        var result = await Service.ListAsync(Admin, query, default);

        Assert.Equal(2, result.Page);
        Assert.Equal(5, result.PageSize);
        Assert.Equal(25, result.TotalCount);
        Assert.Equal(9, Assert.Single(result.Items).Id);
        Assert.Equal("Staff", store.LastListQuery!.Role);
        Assert.Equal("user", store.LastListQuery.Search);
        Assert.Equal("-createdAt", store.LastListQuery.Sort);
        Assert.True(store.LastListQuery.IsActive);
    }

    public static TheoryData<UserListQuery, string> InvalidQueries => new()
    {
        { new() { Page = 0 }, "page" },
        { new() { Page = -1 }, "page" },
        { new() { PageSize = 0 }, "pageSize" },
        { new() { PageSize = 101 }, "pageSize" },
        { new() { Search = new string('x', 65) }, "search" },
        { new() { Role = "1" }, "role" },
        { new() { Role = "supervisor" }, "role" },
        { new() { Sort = "passwordHash" }, "sort" },
        { new() { Sort = null! }, "sort" }
    };

    [Theory]
    [MemberData(nameof(InvalidQueries))]
    public async Task Invalid_list_queries_fail_before_reading_storage(UserListQuery query, string errorKey)
    {
        var failure = await Assert.ThrowsAsync<ValidationException>(() => Service.ListAsync(Admin, query, default));

        Assert.Contains(errorKey, failure.Errors.Keys);
        Assert.Empty(store.Events);
    }

    [Fact]
    public async Task Valid_page_boundaries_are_accepted()
    {
        var result = await Service.ListAsync(Admin, new() { PageSize = 100, Search = new string('x', 64) }, default);
        Assert.Equal(100, result.PageSize);
        Assert.Empty(result.Items);
    }

    [Fact]
    public async Task Get_returns_the_requested_account_without_credentials()
    {
        var account = IdentityFixtures.Account(passwords, 8);
        store.Users.Add(account);

        var result = await Service.GetAsync(Admin, 8, default);

        Assert.Equal(8, result.Id);
        Assert.Equal("Staff", result.Role);
        Assert.DoesNotContain(account.PasswordHash, JsonSerializer.Serialize(result));
        Assert.DoesNotContain("Password", JsonSerializer.Serialize(result));
    }

    [Theory]
    [InlineData("get")]
    [InlineData("role")]
    [InlineData("active")]
    public async Task A_missing_account_returns_not_found_without_saving(string operation)
    {
        await Assert.ThrowsAsync<NotFoundException>(() => Invoke(operation, Admin));
        Assert.DoesNotContain("save", store.Events);
        Assert.DoesNotContain("commit", store.Events);
    }

    [Fact]
    public async Task Create_hashes_the_password_and_commits_an_active_account()
    {
        var password = IdentityFixtures.Password();

        var result = await Service.CreateAsync(Admin, new(" New.User ", password, "sTaFf"), default);

        var user = Assert.Single(store.Users);
        Assert.Equal("New.User", result.UserName);
        Assert.Equal("NEW.USER", user.NormalizedUserName);
        Assert.Equal("Staff", result.Role);
        Assert.True(result.IsActive);
        Assert.Equal(clock.GetUtcNow(), result.CreatedAt);
        Assert.NotEqual(password, user.PasswordHash);
        Assert.True(passwords.Verify(user.PasswordHash, password));
        Assert.Equal(["begin", "find-name", "add", "save", "commit", "dispose"], store.Events);
        Assert.DoesNotContain(password, JsonSerializer.Serialize(result));
        Assert.DoesNotContain(user.PasswordHash, JsonSerializer.Serialize(result));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("0")]
    [InlineData("3")]
    [InlineData("supervisor")]
    [InlineData("")]
    public async Task Create_rejects_roles_outside_the_named_allowlist(string role)
    {
        var failure = await Assert.ThrowsAsync<ValidationException>(() =>
            Service.CreateAsync(Admin, new("new.user", IdentityFixtures.Password(), role), default));

        Assert.Contains("role", failure.Errors.Keys);
        Assert.Empty(store.Events);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("bad user")]
    [InlineData("éclair")]
    [InlineData(".invalid")]
    public async Task Create_rejects_invalid_user_names(string userName)
    {
        var failure = await Assert.ThrowsAsync<ValidationException>(() =>
            Service.CreateAsync(Admin, new(userName, IdentityFixtures.Password(), "Staff"), default));

        Assert.Contains("userName", failure.Errors.Keys);
        Assert.Empty(store.Events);
    }

    [Theory]
    [InlineData(11)]
    [InlineData(129)]
    public async Task Create_rejects_passwords_outside_the_approved_bounds(int length)
    {
        var password = length < 128 ? IdentityFixtures.Password(length) : IdentityFixtures.Password() + new string('a', length - 32);

        var failure = await Assert.ThrowsAsync<ValidationException>(() =>
            Service.CreateAsync(Admin, new("new.user", password, "Staff"), default));

        Assert.Contains("password", failure.Errors.Keys);
        Assert.DoesNotContain(password, failure.ToString());
        Assert.Empty(store.Events);
    }

    [Fact]
    public async Task Duplicate_normalized_user_names_are_conflicts_without_writes()
    {
        store.Users.Add(UserAccount.Create("Existing.User", passwords.Hash(IdentityFixtures.Password()), UserRole.Staff, clock.GetUtcNow()));

        var failure = await Assert.ThrowsAsync<ConflictException>(() =>
            Service.CreateAsync(Admin, new("existing.USER", IdentityFixtures.Password(), "Staff"), default));

        Assert.Equal("duplicate_username", failure.Code);
        Assert.Single(store.Users);
        Assert.Equal(["begin", "find-name", "dispose"], store.Events);
    }

    [Theory]
    [InlineData("role")]
    [InlineData("active")]
    public async Task The_last_active_admin_cannot_be_demoted_or_disabled(string operation)
    {
        var account = IdentityFixtures.Account(passwords, 1, UserRole.Admin);
        store.Users.Add(account);

        var failure = await Assert.ThrowsAsync<ConflictException>(() => Invoke(operation, Admin));

        Assert.Equal("last_active_admin", failure.Code);
        Assert.True(account.IsActive);
        Assert.Equal(UserRole.Admin, account.Role);
        Assert.Equal(1, account.TokenVersion);
        Assert.Equal(["begin", "find-id", "count-admins", "dispose"], store.Events);
    }

    [Fact]
    public async Task An_admin_can_be_demoted_when_another_active_admin_remains()
    {
        var account = IdentityFixtures.Account(passwords, 1, UserRole.Admin);
        store.Users.Add(account);
        store.Users.Add(IdentityFixtures.Account(passwords, 2, UserRole.Admin));

        var result = await Service.ChangeRoleAsync(Admin, 1, new("Staff"), default);

        Assert.Equal("Staff", result.Role);
        Assert.Equal(2, account.TokenVersion);
        Assert.Equal(["begin", "find-id", "count-admins", "save", "commit", "dispose"], store.Events);
    }

    [Fact]
    public async Task An_admin_can_be_disabled_when_another_active_admin_remains()
    {
        var account = IdentityFixtures.Account(passwords, 1, UserRole.Admin);
        store.Users.Add(account);
        store.Users.Add(IdentityFixtures.Account(passwords, 2, UserRole.Admin));

        var result = await Service.SetActiveAsync(Admin, 1, new(false), default);

        Assert.False(result.IsActive);
        Assert.Equal(2, account.TokenVersion);
        Assert.Contains("commit", store.Events);
    }

    [Theory]
    [InlineData("role")]
    [InlineData("active")]
    public async Task Repeating_an_unchanged_admin_setting_preserves_token_version_without_writes(string operation)
    {
        var account = IdentityFixtures.Account(passwords, 1, UserRole.Admin);
        store.Users.Add(account);

        if (operation == "role") await Service.ChangeRoleAsync(Admin, 1, new("aDmIn"), default);
        else await Service.SetActiveAsync(Admin, 1, new(true), default);

        Assert.Equal(1, account.TokenVersion);
        Assert.Equal(["begin", "find-id", "dispose"], store.Events);
    }

    [Fact]
    public async Task Staff_can_be_promoted_and_inactive_accounts_can_be_reenabled()
    {
        var account = IdentityFixtures.Account(passwords, 1, active: false);
        store.Users.Add(account);

        var role = await Service.ChangeRoleAsync(Admin, 1, new("Admin"), default);
        var active = await Service.SetActiveAsync(Admin, 1, new(true), default);

        Assert.Equal("Admin", role.Role);
        Assert.True(active.IsActive);
        Assert.Equal(4, account.TokenVersion);
        Assert.DoesNotContain("count-admins", store.Events);
    }

    [Fact]
    public async Task Set_active_requires_an_explicit_boolean()
    {
        var failure = await Assert.ThrowsAsync<ValidationException>(() => Service.SetActiveAsync(Admin, 1, new(null), default));
        Assert.Contains("isActive", failure.Errors.Keys);
        Assert.Empty(store.Events);
    }

    [Fact]
    public async Task Change_role_rejects_numeric_roles_before_storage_access()
    {
        var failure = await Assert.ThrowsAsync<ValidationException>(() => Service.ChangeRoleAsync(Admin, 1, new("1"), default));
        Assert.Contains("role", failure.Errors.Keys);
        Assert.Empty(store.Events);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("role")]
    [InlineData("active")]
    public async Task A_write_failure_propagates_without_committing(string operation)
    {
        store.Users.Add(IdentityFixtures.Account(passwords, 1));
        store.SaveFailure = new ConflictException("write_conflict", "The account was changed concurrently.");

        var failure = await Assert.ThrowsAsync<ConflictException>(() => operation == "role"
            ? Service.ChangeRoleAsync(Admin, 1, new("Admin"), default)
            : Invoke(operation, Admin));

        Assert.Equal("write_conflict", failure.Code);
        Assert.Contains("save", store.Events);
        Assert.DoesNotContain("commit", store.Events);
        Assert.Equal("dispose", store.Events[^1]);
    }

    private Task Invoke(string operation, Actor actor) => operation switch
    {
        "list" => Service.ListAsync(actor, new(), default),
        "get" => Service.GetAsync(actor, 1, default),
        "create" => Service.CreateAsync(actor, new("new.user", IdentityFixtures.Password(), "Staff"), default),
        "role" => Service.ChangeRoleAsync(actor, 1, new("Staff"), default),
        "active" => Service.SetActiveAsync(actor, 1, new(false), default),
        _ => throw new ArgumentException("Unknown operation.", nameof(operation))
    };
}
