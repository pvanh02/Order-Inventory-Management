using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OrderInventory.Application.Identity;
using OrderInventory.Infrastructure.Persistence;
using OrderInventory.Testing;

namespace OrderInventory.Api.Tests.Identity;

public abstract class ApiTestBase : IAsyncLifetime
{
    protected SqlServerFixture Sql { get; } = new();
    private IdentityApiFactory? factory;
    protected HttpClient Client { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        await Sql.InitializeAsync();
        await Sql.SeedAsync();
        factory = new IdentityApiFactory(Sql, "Development", Settings);
        Client = factory.CreateClient();
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (factory is not null) await factory.DisposeAsync();
        await Sql.DisposeAsync();
    }

    /// <summary>Extra configuration for a test class (for example a Redis connection).</summary>
    protected virtual IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string>();
    protected IServiceProvider Services => factory!.Services;

    protected async Task<LoginResult> LoginAsync(string role = "Admin")
    {
        return await LoginUserAsync(Sql.Configuration[$"Bootstrap:{role}Login"]!, Sql.Configuration[$"Bootstrap:{role}Password"]!);
    }

    protected async Task<LoginResult> LoginUserAsync(string userName, string password)
    {
        using var response = await Client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(userName, password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<LoginResult>() ?? throw new InvalidOperationException("A login result is required.");
    }

    protected void Authorize(LoginResult login) => Client.DefaultRequestHeaders.Authorization = new("Bearer", login.AccessToken);

    protected async Task<UserDto> CreateAsync(string userName, string role = "Staff", string? password = null)
    {
        using var response = await Client.PostAsJsonAsync("/api/v1/users", new CreateUserRequest(userName, password ?? SqlServerFixture.RandomPassword(), role));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var user = await response.Content.ReadFromJsonAsync<UserDto>() ?? throw new InvalidOperationException("A created user is required.");
        Assert.EndsWith($"/api/v1/users/{user.Id}", response.Headers.Location?.ToString());
        return user;
    }

    protected static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var problem = document.RootElement.Clone();
        Assert.Equal((int)expectedStatus, problem.GetProperty("status").GetInt32());
        foreach (var field in new[] { "type", "title", "detail", "instance", "traceId", "errorCode" })
            Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty(field).GetString()), $"ProblemDetails requires {field}.");
        return problem;
    }

    protected static HttpRequestMessage JsonRequest(HttpMethod method, string path, object? body = null) =>
        new(method, path) { Content = body is null ? null : JsonContent.Create(body) };

    protected sealed class IdentityApiFactory(SqlServerFixture sql, string environment, IReadOnlyDictionary<string, string>? settings = null) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            foreach (var pair in sql.Configuration.AsEnumerable().Where(pair => pair.Value is not null))
                builder.UseSetting(pair.Key, pair.Value);
            // When Redis is configured (CI), isolate each host so login counters and cached accounts never leak between test classes.
            builder.UseSetting("Redis:KeyPrefix", $"test:{Guid.NewGuid():N}:");
            foreach (var pair in settings ?? new Dictionary<string, string>())
                builder.UseSetting(pair.Key, pair.Value);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddConfiguration(sql.Configuration));
            builder.ConfigureTestServices(services =>
            {
                // AddInfrastructure reads the connection at registration time; replace only its database options.
                services.RemoveAll<DbContextOptions<OrderInventoryDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<OrderInventoryDbContext>>();
                services.AddDbContext<OrderInventoryDbContext>(options => options.UseSqlServer(sql.ConnectionString));
                services.AddControllers().AddApplicationPart(typeof(TestFaultController).Assembly);
            });
        }
    }
}

[ApiController]
[Route("api/test-only/fault")]
public sealed class TestFaultController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => throw new InvalidOperationException("A test-only private exception message must stay in server diagnostics.");
}
