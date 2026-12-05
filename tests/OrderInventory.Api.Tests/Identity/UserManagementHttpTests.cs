using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Testing;

namespace OrderInventory.Api.Tests.Identity;

public sealed class UserManagementHttpTests : ApiTestBase
{
    [Fact]
    public async Task Admin_login_returns_the_stored_role_and_a_thirty_minute_access_token()
    {
        var before = DateTimeOffset.UtcNow;
        var login = await LoginAsync();

        Assert.Equal("Admin", login.User.Role);
        Assert.True(login.User.IsActive);
        Assert.Equal("Bearer", login.TokenType);
        Assert.InRange(login.ExpiresAt, before.AddMinutes(29), DateTimeOffset.UtcNow.AddMinutes(31));
        Assert.False(string.IsNullOrWhiteSpace(login.AccessToken));
        Authorize(login);
        using var response = await Client.GetAsync($"/api/v1/users/{login.User.Id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("password", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(login.AccessToken, body);
    }

    [Theory]
    [InlineData("GET", "/api/v1/users")]
    [InlineData("GET", "/api/v1/users/1")]
    [InlineData("POST", "/api/v1/users")]
    [InlineData("PATCH", "/api/v1/users/1/role")]
    [InlineData("PATCH", "/api/v1/users/1/active")]
    public async Task Staff_is_forbidden_from_every_real_user_administration_operation(string method, string path)
    {
        Authorize(await LoginAsync("Staff"));
        await using var beforeContext = Sql.CreateContext();
        var before = await beforeContext.UserAccounts.AsNoTracking().OrderBy(user => user.Id)
            .Select(user => new { user.Id, user.Role, user.IsActive, user.TokenVersion }).ToArrayAsync();
        object? body = method == "POST" ? new CreateUserRequest("forbidden.user", SqlServerFixture.RandomPassword(), "Admin")
            : path.EndsWith("/role", StringComparison.Ordinal) ? new ChangeRoleRequest("Staff")
            : path.EndsWith("/active", StringComparison.Ordinal) ? new SetActiveRequest(false) : null;
        using var request = JsonRequest(new HttpMethod(method), path, body);

        using var response = await Client.SendAsync(request);

        await ProblemAsync(response, HttpStatusCode.Forbidden);
        await using var afterContext = Sql.CreateContext();
        var after = await afterContext.UserAccounts.AsNoTracking().OrderBy(user => user.Id)
            .Select(user => new { user.Id, user.Role, user.IsActive, user.TokenVersion }).ToArrayAsync();
        Assert.Equal(before, after);
    }

    [Fact]
    public async Task Admin_create_list_filter_sort_page_and_get_use_real_persisted_accounts()
    {
        Authorize(await LoginAsync());
        var zulu = await CreateAsync("slice.zulu");
        var alpha = await CreateAsync("slice.alpha");
        await CreateAsync("slice.bravo", "Admin");

        var first = await Client.GetFromJsonAsync<PagedResult<UserDto>>("/api/v1/users?search=slice.&role=staff&isActive=true&sort=userName&page=1&pageSize=1");
        Assert.NotNull(first);
        Assert.Equal(2, first.TotalCount);
        Assert.Equal(1, first.Page);
        Assert.Equal(1, first.PageSize);
        Assert.Equal(alpha.Id, Assert.Single(first.Items).Id);
        var second = await Client.GetFromJsonAsync<PagedResult<UserDto>>("/api/v1/users?search=slice.&role=staff&sort=userName&page=2&pageSize=1");
        Assert.NotNull(second);
        Assert.Equal(zulu.Id, Assert.Single(second.Items).Id);
        var detail = await Client.GetFromJsonAsync<UserDto>($"/api/v1/users/{alpha.Id}");
        Assert.Equal(alpha, detail);

        using var disabled = await Client.PatchAsJsonAsync($"/api/v1/users/{alpha.Id}/active", new SetActiveRequest(false));
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        var filtered = await Client.GetFromJsonAsync<PagedResult<UserDto>>("/api/v1/users?search=slice.&isActive=false&sort=-id");
        Assert.NotNull(filtered);
        Assert.Equal(alpha.Id, Assert.Single(filtered.Items).Id);
    }

    [Fact]
    public async Task Duplicate_case_normalized_login_is_a_conflict_and_never_inserts_an_extra_row()
    {
        Authorize(await LoginAsync());
        await CreateAsync("Unique.User");

        using var response = await Client.PostAsJsonAsync("/api/v1/users", new CreateUserRequest("unique.USER", SqlServerFixture.RandomPassword(), "Staff"));

        var problem = await ProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("duplicate_username", problem.GetProperty("errorCode").GetString());
        await using var context = Sql.CreateContext();
        Assert.Equal(1, await context.UserAccounts.CountAsync(user => user.NormalizedUserName == "UNIQUE.USER"));
    }

    [Theory]
    [InlineData("role")]
    [InlineData("active")]
    public async Task The_last_active_admin_is_protected_from_demotion_and_disabling(string setting)
    {
        var login = await LoginAsync();
        Authorize(login);
        object body = setting == "role" ? new ChangeRoleRequest("Staff") : new SetActiveRequest(false);
        using var request = JsonRequest(HttpMethod.Patch, $"/api/v1/users/{login.User.Id}/{setting}", body);

        using var response = await Client.SendAsync(request);

        var problem = await ProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("last_active_admin", problem.GetProperty("errorCode").GetString());
        await using var context = Sql.CreateContext();
        var account = await context.UserAccounts.SingleAsync(user => user.Id == login.User.Id);
        Assert.True(account.IsActive);
        Assert.Equal("Admin", account.Role.ToString());
        Assert.Equal(1, account.TokenVersion);
        using var stillAuthorized = await Client.GetAsync("/api/v1/users");
        Assert.Equal(HttpStatusCode.OK, stillAuthorized.StatusCode);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=101")]
    [InlineData("pageSize=0")]
    [InlineData("sort=passwordHash")]
    [InlineData("role=1")]
    [InlineData("page=invalid")]
    public async Task Invalid_list_queries_return_field_validation_problems(string query)
    {
        Authorize(await LoginAsync());

        using var response = await Client.GetAsync("/api/v1/users?" + query);

        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(JsonValueKind.Object, problem.GetProperty("errors").ValueKind);
        Assert.NotEmpty(problem.GetProperty("errors").EnumerateObject());
    }

    [Fact]
    public async Task Invalid_create_payload_never_echoes_the_password_or_inserts_an_account()
    {
        Authorize(await LoginAsync());
        var password = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(4));
        using var response = await Client.PostAsJsonAsync("/api/v1/users", new CreateUserRequest("invalid user", password, "1"));

        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(JsonValueKind.Object, problem.GetProperty("errors").ValueKind);
        Assert.DoesNotContain(password, await response.Content.ReadAsStringAsync());
        await using var context = Sql.CreateContext();
        Assert.Equal(2, await context.UserAccounts.CountAsync());
    }

    [Theory]
    [InlineData("{ \"userName\":")]
    [InlineData("{ \"isActive\": \"not-a-boolean\" }")]
    [InlineData("{}")]
    public async Task Invalid_json_and_missing_active_state_return_validation_problems(string json)
    {
        Authorize(await LoginAsync());
        using var content = new StringContent(json, Encoding.UTF8, "application/json");

        using var response = await Client.PatchAsync("/api/v1/users/1/active", content);

        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal(JsonValueKind.Object, problem.GetProperty("errors").ValueKind);
    }

    [Fact]
    public async Task Missing_users_return_a_problem_without_internal_exception_details()
    {
        Authorize(await LoginAsync());
        using var response = await Client.GetAsync("/api/v1/users/2147483647");
        await ProblemAsync(response, HttpStatusCode.NotFound);
        Assert.DoesNotContain("Exception", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unexpected_faults_return_a_sanitized_problem_from_the_real_exception_pipeline()
    {
        Authorize(await LoginAsync());

        using var response = await Client.GetAsync("/api/test-only/fault");

        await ProblemAsync(response, HttpStatusCode.InternalServerError);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("test-only private", body);
        Assert.DoesNotContain("InvalidOperationException", body);
        Assert.DoesNotContain("StackTrace", body);
        Assert.DoesNotContain(Sql.Configuration["Jwt:SigningKeyBase64"]!, body);
        Assert.DoesNotContain(Sql.Configuration["Bootstrap:AdminPassword"]!, body);
    }
}
