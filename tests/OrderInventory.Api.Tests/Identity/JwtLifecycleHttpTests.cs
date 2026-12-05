using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;
using OrderInventory.Application.Identity;
using OrderInventory.Testing;

namespace OrderInventory.Api.Tests.Identity;

public sealed class JwtLifecycleHttpTests : ApiTestBase
{
    [Theory]
    [InlineData("wrong")]
    [InlineData("unknown")]
    [InlineData("inactive")]
    public async Task Incorrect_unknown_and_inactive_logins_share_the_same_safe_authentication_problem(string reason)
    {
        if (reason == "inactive")
        {
            Authorize(await LoginAsync());
            var staff = await LoginAsync("Staff");
            using var disabled = await Client.PatchAsJsonAsync($"/api/v1/users/{staff.User.Id}/active", new SetActiveRequest(false));
            Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
            Client.DefaultRequestHeaders.Authorization = null;
        }
        var name = reason == "unknown" ? "unknown.account" : Sql.Configuration["Bootstrap:StaffLogin"]!;
        var password = reason == "wrong" ? SqlServerFixture.RandomPassword() : Sql.Configuration["Bootstrap:StaffPassword"]!;

        using var response = await Client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(name, password));

        var problem = await ProblemAsync(response, HttpStatusCode.Unauthorized);
        Assert.Equal("The user name or password is incorrect.", problem.GetProperty("detail").GetString());
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(password, body);
        Assert.DoesNotContain("accessToken", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passwordHash", body, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("malformed")]
    [InlineData("signature")]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("expired")]
    [InlineData("future")]
    [InlineData("missing-version")]
    [InlineData("wrong-version")]
    [InlineData("missing-subject")]
    [InlineData("unknown-subject")]
    [InlineData("wrong-role")]
    public async Task Invalid_tokens_fail_real_bearer_validation_with_a_safe_challenge(string variant)
    {
        var login = await LoginAsync();
        var key = variant == "signature" ? RandomNumberGenerator.GetBytes(32) : Convert.FromBase64String(Sql.Configuration["Jwt:SigningKeyBase64"]!);
        var now = DateTime.UtcNow;
        var claims = new List<Claim>
        {
            new("role", variant == "wrong-role" ? "Staff" : "Admin"),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };
        if (variant != "missing-subject")
            claims.Add(new(JwtRegisteredClaimNames.Sub, variant == "unknown-subject" ? int.MaxValue.ToString(CultureInfo.InvariantCulture) : login.User.Id.ToString(CultureInfo.InvariantCulture)));
        if (variant != "missing-version") claims.Add(new("token_version", variant == "wrong-version" ? "2" : "1"));
        var token = new JwtSecurityToken(
            Sql.Configuration["Jwt:Issuer"] + (variant == "issuer" ? ".other" : ""),
            Sql.Configuration["Jwt:Audience"] + (variant == "audience" ? ".other" : ""),
            claims,
            notBefore: variant == "future" ? now.AddHours(1) : now.AddHours(-2),
            expires: variant == "expired" ? now.AddHours(-1) : now.AddHours(2),
            signingCredentials: new(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256));
        var encoded = variant == "malformed" ? "not-a-valid-token" : new JwtSecurityTokenHandler().WriteToken(token);
        Client.DefaultRequestHeaders.Authorization = new("Bearer", encoded);

        using var response = await Client.GetAsync("/api/v1/users");

        await ProblemAsync(response, HttpStatusCode.Unauthorized);
        Assert.Contains(response.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Bearer");
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(encoded, body);
        Assert.DoesNotContain(Sql.Configuration["Jwt:SigningKeyBase64"]!, body);
        Assert.DoesNotContain("SecurityToken", body);
    }

    [Fact]
    public async Task Promotion_invalidates_the_old_token_and_a_fresh_login_uses_the_new_role()
    {
        var admin = await LoginAsync();
        var staff = await LoginAsync("Staff");
        Authorize(admin);

        using var changed = await Client.PatchAsJsonAsync($"/api/v1/users/{staff.User.Id}/role", new ChangeRoleRequest("Admin"));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Authorize(staff);
        using var oldToken = await Client.GetAsync("/api/v1/users");
        await ProblemAsync(oldToken, HttpStatusCode.Unauthorized);
        var fresh = await LoginAsync("Staff");
        Assert.Equal("Admin", fresh.User.Role);
        Authorize(fresh);
        using var newToken = await Client.GetAsync("/api/v1/users");
        Assert.Equal(HttpStatusCode.OK, newToken.StatusCode);
    }

    [Fact]
    public async Task Demotion_invalidates_existing_admin_tokens_on_the_next_request()
    {
        var bootstrap = await LoginAsync();
        Authorize(bootstrap);
        var password = SqlServerFixture.RandomPassword();
        var account = await CreateAsync("second.admin", "Admin", password);
        var second = await LoginUserAsync(account.UserName, password);

        using var changed = await Client.PatchAsJsonAsync($"/api/v1/users/{account.Id}/role", new ChangeRoleRequest("Staff"));
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Authorize(second);
        using var oldToken = await Client.GetAsync("/api/v1/users");
        await ProblemAsync(oldToken, HttpStatusCode.Unauthorized);
        var fresh = await LoginUserAsync(account.UserName, password);
        Assert.Equal("Staff", fresh.User.Role);
        Authorize(fresh);
        using var forbidden = await Client.GetAsync("/api/v1/users");
        await ProblemAsync(forbidden, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Disabling_revokes_the_token_and_reenabling_does_not_resurrect_it()
    {
        var admin = await LoginAsync();
        var staff = await LoginAsync("Staff");
        Authorize(admin);
        using var disabled = await Client.PatchAsJsonAsync($"/api/v1/users/{staff.User.Id}/active", new SetActiveRequest(false));
        Assert.Equal(HttpStatusCode.OK, disabled.StatusCode);
        Authorize(staff);
        using var revoked = await Client.GetAsync("/api/v1/users");
        await ProblemAsync(revoked, HttpStatusCode.Unauthorized);
        Authorize(admin);
        using var enabled = await Client.PatchAsJsonAsync($"/api/v1/users/{staff.User.Id}/active", new SetActiveRequest(true));
        Assert.Equal(HttpStatusCode.OK, enabled.StatusCode);
        Authorize(staff);
        using var stillRevoked = await Client.GetAsync("/api/v1/users");
        await ProblemAsync(stillRevoked, HttpStatusCode.Unauthorized);
        var fresh = await LoginAsync("Staff");
        Authorize(fresh);
        using var normalStaff = await Client.GetAsync("/api/v1/users");
        await ProblemAsync(normalStaff, HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("role")]
    [InlineData("active")]
    public async Task Unchanged_admin_settings_keep_the_existing_token_valid(string setting)
    {
        var admin = await LoginAsync();
        Authorize(admin);
        object body = setting == "role" ? new ChangeRoleRequest("Admin") : new SetActiveRequest(true);
        using var request = JsonRequest(HttpMethod.Patch, $"/api/v1/users/{admin.User.Id}/{setting}", body);

        using var unchanged = await Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, unchanged.StatusCode);
        using var response = await Client.GetAsync("/api/v1/users");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
