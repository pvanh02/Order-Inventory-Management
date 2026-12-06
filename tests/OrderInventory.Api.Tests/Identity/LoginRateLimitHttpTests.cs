using System.Net;
using System.Net.Http.Json;
using OrderInventory.Application.Identity;

namespace OrderInventory.Api.Tests.Identity;

public sealed class LoginRateLimitHttpTests : ApiTestBase
{
    [Fact]
    public async Task Repeated_wrong_passwords_return_429_problem_with_retry_after_and_generic_detail()
    {
        var userName = Sql.Configuration["Bootstrap:StaffLogin"]!;
        for (var i = 0; i < 5; i++)
        {
            using var wrong = await Client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, "wrong-password-123"));
            Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        }
        using var blocked = await Client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, Sql.Configuration["Bootstrap:StaffPassword"]!));
        var problem = await ProblemAsync(blocked, (HttpStatusCode)429);
        Assert.Equal("too_many_attempts", problem.GetProperty("errorCode").GetString());
        Assert.DoesNotContain(userName, problem.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.True(blocked.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        // The Admin account from the same client is not affected by the Staff failures.
        await LoginAsync("Admin");
    }
}
