using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrderInventory.Api.Tests.Identity;
using OrderInventory.Application.Common;
using OrderInventory.Application.Customers;

namespace OrderInventory.Api.Tests.Customers;

public sealed class CustomerHttpTests : ApiTestBase
{
    [Theory]
    [InlineData("Admin")]
    [InlineData("Staff")]
    public async Task Allowed_roles_complete_create_read_update_list_with_normalized_dto(string role)
    {
        var login = await LoginAsync(role);
        Authorize(login);
        using var response = await Client.PostAsJsonAsync("/api/v1/customers", new
        {
            name = "  Nguyễn An  ", phone = " 0900123456 ", email = " an@example.test ", address = " Test address ",
            actorId = int.MaxValue, isDeleted = true, id = int.MaxValue, createdAt = DateTimeOffset.UnixEpoch
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = (await response.Content.ReadFromJsonAsync<CustomerDto>())!;
        Assert.EndsWith($"/api/v1/customers/{created.Id}", response.Headers.Location?.ToString());
        Assert.NotEqual(int.MaxValue, created.Id);
        Assert.True(created.CreatedAt > DateTimeOffset.UnixEpoch);
        Assert.Equal("Nguyễn An", created.Name);
        Assert.Equal("0900123456", created.Phone);
        Assert.Equal("an@example.test", created.Email);
        Assert.Equal("Test address", created.Address);
        var raw = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.False(raw.TryGetProperty("rowVersion", out _));
        Assert.False(raw.TryGetProperty("isDeleted", out _));
        using (var read = await Client.GetAsync(response.Headers.Location))
        {
            Assert.Equal(HttpStatusCode.OK, read.StatusCode);
            Assert.Equal(created, await read.Content.ReadFromJsonAsync<CustomerDto>());
        }
        using (var update = await Client.PutAsJsonAsync($"/api/v1/customers/{created.Id}", new CustomerRequest("Updated", " ", " ", " ")))
        {
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
            var updated = (await update.Content.ReadFromJsonAsync<CustomerDto>())!;
            Assert.Equal("Updated", updated.Name);
            Assert.Null(updated.Phone);
            Assert.Null(updated.Email);
            Assert.Null(updated.Address);
            Assert.Equal(created.CreatedAt, updated.CreatedAt);
        }
        using var list = await Client.GetAsync("/api/v1/customers?search=Updated&sort=-name&page=1&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var page = (await list.Content.ReadFromJsonAsync<PagedResult<CustomerDto>>())!;
        Assert.Equal(1, page.TotalCount);
        Assert.Equal(created.Id, Assert.Single(page.Items).Id);
        await using var verify = Sql.CreateContext();
        Assert.Equal(2, await verify.UserAccounts.CountAsync());
        Assert.All(await verify.CustomerAuditEntries.ToListAsync(), item => Assert.Equal(login.User.Id, item.ActorId));
    }

    [Fact]
    public async Task Admin_reads_change_history_after_repeat_delete_without_exposing_contact_values()
    {
        var staff = await LoginAsync("Staff");
        Authorize(staff);
        var created = await CreateCustomerAsync(new("Original", "0900111222", "private@example.test", "Private address"));
        using (var update = await Client.PutAsJsonAsync($"/api/v1/customers/{created.Id}", new CustomerRequest("Renamed", "0900111222", "private@example.test", "Private address")))
            Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var admin = await LoginAsync();
        Authorize(admin);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var delete = await Client.DeleteAsync($"/api/v1/customers/{created.Id}");
            Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        }
        using (var get = await Client.GetAsync($"/api/v1/customers/{created.Id}")) await ProblemAsync(get, HttpStatusCode.NotFound);
        using (var update = await Client.PutAsJsonAsync($"/api/v1/customers/{created.Id}", new CustomerRequest("Revive"))) await ProblemAsync(update, HttpStatusCode.NotFound);
        using (var list = await Client.GetAsync("/api/v1/customers"))
            Assert.Equal(0, (await list.Content.ReadFromJsonAsync<PagedResult<CustomerDto>>())!.TotalCount);
        using var history = await Client.GetAsync($"/api/v1/customers/{created.Id}/history?pageSize=2");
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        var text = await history.Content.ReadAsStringAsync();
        Assert.DoesNotContain("0900111222", text);
        Assert.DoesNotContain("private@example.test", text);
        Assert.DoesNotContain("Private address", text);
        Assert.DoesNotContain("Original", text);
        var events = (await history.Content.ReadFromJsonAsync<PagedResult<CustomerAuditDto>>())!;
        Assert.Equal(3, events.TotalCount);
        Assert.Equal(new[] { "Deleted", "Updated" }, events.Items.Select(item => item.Action));
        Assert.Equal(admin.User.Id, events.Items[0].ActorId);
        Assert.Equal(staff.User.Id, events.Items[1].ActorId);
        Assert.Equal(new[] { "isDeleted" }, events.Items[0].ChangedFields);
        Assert.Equal(new[] { "name" }, events.Items[1].ChangedFields);
        using var older = await Client.GetAsync($"/api/v1/customers/{created.Id}/history?page=2&pageSize=2");
        Assert.Equal("Created", Assert.Single((await older.Content.ReadFromJsonAsync<PagedResult<CustomerAuditDto>>())!.Items).Action);
    }

    [Theory]
    [InlineData("DELETE", "/api/v1/customers/2147483647")]
    [InlineData("GET", "/api/v1/customers/2147483647/history")]
    public async Task Staff_is_forbidden_before_existence_checks(string method, string route)
    {
        Authorize(await LoginAsync("Staff"));
        using var request = new HttpRequestMessage(new HttpMethod(method), route);
        using var response = await Client.SendAsync(request);
        await ProblemAsync(response, HttpStatusCode.Forbidden);
        await using var verify = Sql.CreateContext();
        Assert.Empty(await verify.CustomerAuditEntries.ToListAsync());
    }

    [Theory]
    [InlineData("GET", "/api/v1/customers")]
    [InlineData("GET", "/api/v1/customers/1")]
    [InlineData("POST", "/api/v1/customers")]
    [InlineData("PUT", "/api/v1/customers/1")]
    [InlineData("DELETE", "/api/v1/customers/1")]
    [InlineData("GET", "/api/v1/customers/1/history")]
    public async Task Customer_endpoints_require_jwt(string method, string route)
    {
        using var request = JsonRequest(new HttpMethod(method), route, method is "POST" or "PUT" ? new { name = "Customer" } : null);
        using var response = await Client.SendAsync(request);
        await ProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("email")]
    [InlineData("phone")]
    [InlineData("address")]
    public async Task Invalid_profile_returns_validation_problem_and_persists_nothing(string field)
    {
        Authorize(await LoginAsync("Staff"));
        var request = field switch
        {
            "name" => new CustomerRequest(" "),
            "email" => new("Customer", Email: "invalid-email"),
            "phone" => new("Customer", Phone: new string('1', 33)),
            _ => new("Customer", Address: new string('a', 1001))
        };
        using var response = await Client.PostAsJsonAsync("/api/v1/customers", request);
        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _));
        await using var verify = Sql.CreateContext();
        Assert.Equal(0, await verify.Customers.CountAsync());
        Assert.Equal(0, await verify.CustomerAuditEntries.CountAsync());
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=101")]
    [InlineData("sort=phone")]
    public async Task Invalid_customer_query_returns_problem(string query)
    {
        Authorize(await LoginAsync());
        using var response = await Client.GetAsync("/api/v1/customers?" + query);
        await ProblemAsync(response, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task History_paging_and_missing_customer_return_clear_problems()
    {
        Authorize(await LoginAsync());
        var customer = await CreateCustomerAsync(new("Customer"));
        using (var bad = await Client.GetAsync($"/api/v1/customers/{customer.Id}/history?pageSize=0")) await ProblemAsync(bad, HttpStatusCode.BadRequest);
        using (var missing = await Client.GetAsync("/api/v1/customers/2147483647/history")) await ProblemAsync(missing, HttpStatusCode.NotFound);
        using (var missing = await Client.DeleteAsync("/api/v1/customers/2147483647")) await ProblemAsync(missing, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Openapi_exposes_profile_limits_history_and_dto_without_internal_columns()
    {
        using var response = await Client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/customers/{id}/history", out _));
        Assert.True(root.GetProperty("paths").GetProperty("/api/v1/customers/{id}/history").GetProperty("get").GetProperty("responses").TryGetProperty("200", out _),
            "The history success response is missing from OpenAPI.");
        foreach (var (path, method) in new[] { ("/api/v1/customers", "get"), ("/api/v1/customers/{id}", "get"), ("/api/v1/customers/{id}", "put") })
            Assert.True(root.GetProperty("paths").GetProperty(path).GetProperty(method).GetProperty("responses").TryGetProperty("200", out _));
        var schemas = root.GetProperty("components").GetProperty("schemas");
        var request = schemas.GetProperty("CustomerRequest");
        Assert.Contains(request.GetProperty("required").EnumerateArray(), item => item.GetString() == "name");
        Assert.Equal(200, request.GetProperty("properties").GetProperty("name").GetProperty("maxLength").GetInt32());
        Assert.Equal(254, request.GetProperty("properties").GetProperty("email").GetProperty("maxLength").GetInt32());
        Assert.Equal(32, request.GetProperty("properties").GetProperty("phone").GetProperty("maxLength").GetInt32());
        Assert.Equal(1000, request.GetProperty("properties").GetProperty("address").GetProperty("maxLength").GetInt32());
        Assert.False(schemas.GetProperty("CustomerDto").GetProperty("properties").TryGetProperty("rowVersion", out _));
        Assert.False(schemas.GetProperty("CustomerAuditDto").GetProperty("properties").TryGetProperty("email", out _));
    }

    private async Task<CustomerDto> CreateCustomerAsync(CustomerRequest request)
    {
        using var response = await Client.PostAsJsonAsync("/api/v1/customers", request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<CustomerDto>())!;
    }
}
