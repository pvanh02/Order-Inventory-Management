using System.Net;
using System.Text.Json;

namespace OrderInventory.Api.Tests.Identity;

public sealed class OpenApiHttpTests : ApiTestBase
{
    [Fact]
    public async Task Development_serves_public_swagger_with_bearer_and_safe_identity_schemas()
    {
        using var ui = await Client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, ui.StatusCode);
        using var response = await Client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var schemes = root.GetProperty("components").GetProperty("securitySchemes");
        Assert.Contains(schemes.EnumerateObject(), item =>
            item.Value.TryGetProperty("scheme", out var scheme) && string.Equals(scheme.GetString(), "bearer", StringComparison.OrdinalIgnoreCase));
        var schemas = root.GetProperty("components").GetProperty("schemas");
        var properties = schemas.GetProperty("UserDto").GetProperty("properties");
        Assert.False(properties.TryGetProperty("password", out _));
        Assert.False(properties.TryGetProperty("passwordHash", out _));
        Assert.True(properties.TryGetProperty("role", out _));
        var login = root.GetProperty("paths").GetProperty("/api/v1/auth/login").GetProperty("post");
        Assert.True(!login.TryGetProperty("security", out var security) || security.GetArrayLength() == 0);
        var users = root.GetProperty("paths").GetProperty("/api/v1/users").GetProperty("get");
        Assert.True(
            (users.TryGetProperty("security", out var userSecurity) && userSecurity.GetArrayLength() > 0) ||
            (root.TryGetProperty("security", out var globalSecurity) && globalSecurity.GetArrayLength() > 0));
        var body = root.GetRawText();
        Assert.DoesNotContain(Sql.Configuration["Jwt:SigningKeyBase64"]!, body);
        Assert.DoesNotContain(Sql.Configuration["Bootstrap:AdminPassword"]!, body);
    }

    [Fact]
    public async Task Production_does_not_publish_anonymous_swagger_documents_or_ui()
    {
        await using var production = new IdentityApiFactory(Sql, "Production");
        using var client = production.CreateClient();
        foreach (var path in new[] { "/swagger/index.html", "/swagger/v1/swagger.json" })
        {
            using var response = await client.GetAsync(path);
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.NotFound });
            Assert.DoesNotContain("Swagger UI", await response.Content.ReadAsStringAsync());
        }
    }
}
