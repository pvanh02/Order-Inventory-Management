using System.Net;

namespace OrderInventory.Api.Tests.Identity;

public sealed class AuthenticationBoundaryTests : ApiTestBase
{
    [Theory]
    [InlineData("/api/v1/users")]
    [InlineData("/api/private-unknown")]
    public async Task Anonymous_user_administration_requires_authentication(string path)
    {
        using var response = await Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(response.Headers.WwwAuthenticate, challenge => challenge.Scheme == "Bearer");
    }
}
