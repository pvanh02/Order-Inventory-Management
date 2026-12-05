using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using OrderInventory.Api.Tests.Identity;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Common;
using OrderInventory.Application.Customers;
using OrderInventory.Application.Inventory;
using OrderInventory.Application.Orders;

namespace OrderInventory.Api.Tests.Orders;

public sealed class OrderHttpTests : ApiTestBase
{
    [Fact]
    public async Task Create_trusts_server_fields_merges_lines_and_staff_reads_another_users_order()
    {
        var (customer, product) = await SetupAsync();
        using var created = await Client.PostAsJsonAsync("/api/v1/orders", new { customerId = customer, lines = new[] { new { productId = product, quantity = 1, unitPrice = 1 }, new { productId = product, quantity = 1, unitPrice = 1 } }, total = 1, createdBy = int.MaxValue, status = "Completed" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = (await created.Content.ReadFromJsonAsync<OrderDto>())!;
        Assert.EndsWith($"/api/v1/orders/{order.Id}", created.Headers.Location!.ToString());
        Assert.Equal(50, order.Total);
        Assert.Equal("Pending", order.Status);
        Assert.NotEqual(int.MaxValue, order.CreatedBy);
        Assert.Null(order.CompletedAt);
        Assert.Equal(2, Assert.Single(order.Lines).Quantity);
        Authorize(await LoginAsync("Staff"));
        using var read = await Client.GetAsync(created.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(order.Id, (await read.Content.ReadFromJsonAsync<OrderDto>())!.Id);
        using var history = await Client.GetAsync($"/api/v1/inventory/movements?productId={product}&type=Sale");
        Assert.Equal("Sale", Assert.Single((await history.Content.ReadFromJsonAsync<PagedResult<MovementDto>>())!.Items).Type);
    }
    [Fact]
    public async Task Idempotency_key_replays_rejects_mismatch_and_validates_format()
    {
        var (customer, product) = await SetupAsync();
        async Task<HttpResponseMessage> Post(string key, int quantity)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/orders") { Content = JsonContent.Create(new CreateOrderRequest(customer, [new(product, quantity)])) };
            request.Headers.Add("Idempotency-Key", key);
            return await Client.SendAsync(request);
        }
        var key = Guid.NewGuid().ToString();
        using var first = await Post(key, 1);
        using var second = await Post(key, 1);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal("true", Assert.Single(second.Headers.GetValues("Idempotent-Replayed")));
        Assert.Equal((await first.Content.ReadFromJsonAsync<OrderDto>())!.Id, (await second.Content.ReadFromJsonAsync<OrderDto>())!.Id);
        using var mismatch = await Post(key, 2);
        Assert.Equal("idempotency_key_mismatch", (await ProblemAsync(mismatch, HttpStatusCode.UnprocessableEntity)).GetProperty("errorCode").GetString());
        using var invalid = await Post("not a key!", 1);
        await ProblemAsync(invalid, HttpStatusCode.BadRequest);
        await using var verify = Sql.CreateContext();
        Assert.Equal(1, await verify.Orders.CountAsync());
        Assert.Equal(1, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == product)).OnHand);
    }

    [Fact]
    public async Task Staff_can_create_and_admin_can_read_the_order()
    {
        var (customer, product) = await SetupAsync();
        var staff = await LoginAsync("Staff"); Authorize(staff);
        using var created = await Client.PostAsJsonAsync("/api/v1/orders", new CreateOrderRequest(customer, [new(product, 1)]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var order = (await created.Content.ReadFromJsonAsync<OrderDto>())!;
        Assert.Equal(staff.User.Id, order.CreatedBy);
        Authorize(await LoginAsync());
        using var read = await Client.GetAsync($"/api/v1/orders/{order.Id}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
    }
    [Fact]
    public async Task Shortage_returns_problem_and_leaves_no_order_line_or_sale()
    {
        var (customer, product) = await SetupAsync();
        using var response = await Client.PostAsJsonAsync("/api/v1/orders", new CreateOrderRequest(customer, [new(product, 3)]));
        var problem = await ProblemAsync(response, HttpStatusCode.Conflict);
        Assert.Equal("insufficient_stock", problem.GetProperty("errorCode").GetString());
        await using var verify = Sql.CreateContext();
        Assert.Equal(0, await verify.Orders.CountAsync()); Assert.Equal(0, await verify.OrderLines.CountAsync());
        Assert.Equal(2, (await verify.InventoryBalances.SingleAsync(item => item.ProductId == product)).OnHand);
    }
    [Theory]
    [InlineData("customer")]
    [InlineData("lines")]
    [InlineData("quantity")]
    [InlineData("null-line")]
    public async Task Invalid_order_returns_validation_problem(string kind)
    {
        Authorize(await LoginAsync("Staff"));
        var request = kind switch { "customer" => new CreateOrderRequest(0, [new(1, 1)]), "lines" => new(1, []), "quantity" => new(1, [new(1, -1)]), _ => new(1, [null!]) };
        using var response = await Client.PostAsJsonAsync("/api/v1/orders", request);
        await ProblemAsync(response, HttpStatusCode.BadRequest);
    }
    [Theory]
    [InlineData("GET", "/api/v1/orders/1")]
    [InlineData("POST", "/api/v1/orders")]
    public async Task Order_endpoints_require_jwt(string method, string path)
    {
        using var request = JsonRequest(new(method), path, new { customerId = 1, lines = new[] { new { productId = 1, quantity = 1 } } });
        using var response = await Client.SendAsync(request);
        await ProblemAsync(response, HttpStatusCode.Unauthorized);
    }
    [Fact]
    public async Task Commit_unknown_problem_exposes_reconciliation_id_without_internals()
    {
        Authorize(await LoginAsync());
        using var response = await Client.GetAsync("/api/test-only/order-commit");
        var problem = await ProblemAsync(response, HttpStatusCode.ServiceUnavailable);
        Assert.Equal("commit_outcome_unknown", problem.GetProperty("errorCode").GetString());
        Assert.Equal(123, problem.GetProperty("orderId").GetInt32());
    }
    [Fact]
    public async Task Openapi_documents_order_success_and_validation_limits()
    {
        using var response = await Client.GetAsync("/swagger/v1/swagger.json");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var post = doc.RootElement.GetProperty("paths").GetProperty("/api/v1/orders").GetProperty("post");
        Assert.True(post.GetProperty("responses").TryGetProperty("201", out _));
        var schema = doc.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("CreateOrderRequest");
        Assert.Equal(100, schema.GetProperty("properties").GetProperty("lines").GetProperty("maxItems").GetInt32());
    }
    private async Task<(int Customer, int Product)> SetupAsync()
    {
        Authorize(await LoginAsync());
        using var c = await Client.PostAsJsonAsync("/api/v1/customers", new CustomerRequest("Customer"));
        var customer = (await c.Content.ReadFromJsonAsync<CustomerDto>())!.Id;
        using var category = await Client.PostAsJsonAsync("/api/v1/categories", new CategoryRequest("Orders"));
        var categoryId = (await category.Content.ReadFromJsonAsync<CategoryDto>())!.Id;
        using var p = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductRequest(categoryId, "ORDER-TEST", "Product", 25));
        var product = (await p.Content.ReadFromJsonAsync<ProductDto>())!.Id;
        using var stock = await Client.PostAsJsonAsync("/api/v1/inventory/receipts", new ReceiptRequest(product, 2));
        Assert.Equal(HttpStatusCode.OK, stock.StatusCode);
        return (customer, product);
    }
}

[ApiController, Authorize, Route("api/test-only/order-commit")]
public sealed class OrderCommitFaultController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => throw new CommitOutcomeUnknownException(123);
}
