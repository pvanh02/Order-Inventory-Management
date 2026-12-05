using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using OrderInventory.Api.Tests.Identity;

namespace OrderInventory.Api.Tests.Acceptance;

public sealed class LocalAcceptanceTests : ApiTestBase
{
    [Fact]
    public async Task Readme_api_inventory_matches_published_OpenApi_operations()
    {
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
        var readme=await File.ReadAllTextAsync(Path.Combine(root,"README.md"));
        var listed=Regex.Matches(readme,@"\|\s*(GET|POST|PUT|PATCH|DELETE)\s*\|\s*`([^`]+)`")
            .Select(m=>m.Groups[1].Value+" "+m.Groups[2].Value).Order().ToArray();
        using var response=await Client.GetAsync("/swagger/v1/swagger.json");Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        using var json=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var published=json.RootElement.GetProperty("paths").EnumerateObject().Where(p=>p.Name.StartsWith("/api/v1/",StringComparison.Ordinal))
            .SelectMany(p=>p.Value.EnumerateObject().Where(x=>new[]{"get","post","put","patch","delete"}.Contains(x.Name)).Select(x=>x.Name.ToUpperInvariant()+" "+p.Name)).Order().ToArray();
        Assert.NotEmpty(listed);Assert.Equal(published,listed);
    }
}
