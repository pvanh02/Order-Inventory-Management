using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrderInventory.Api.Tests.Identity;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Common;
using OrderInventory.Application.Customers;
using OrderInventory.Application.Inventory;
using OrderInventory.Application.Orders;

namespace OrderInventory.Api.Tests.Orders;

public sealed class OrderListHttpTests : ApiTestBase
{
    [Fact]
    public async Task Staff_lists_admin_and_staff_orders_with_matching_count_filters_and_stable_pages()
    {
        var (customer, product) = await SampleAsync();
        var adminOrder = await OrderAsync(customer, product, 1);
        var staff = await LoginAsync("Staff"); Authorize(staff);
        var staffOrder = await OrderAsync(customer, product, 1);
        using var response = await Client.GetAsync($"/api/v1/orders?customerId={customer}&productId={product}&status=pending&minTotal=25&maxTotal=25&sort=total&page=2&pageSize=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = (await response.Content.ReadFromJsonAsync<PagedResult<OrderSummaryDto>>())!;
        Assert.Equal(2, result.TotalCount);
        Assert.Equal(staffOrder.Id, Assert.Single(result.Items).Id);
        Assert.Equal(1, result.Items[0].LineCount);
        using var adminFilter = await Client.GetAsync($"/api/v1/orders?createdBy={adminOrder.CreatedBy}&sort=-id");
        Assert.Equal(adminOrder.Id, Assert.Single((await adminFilter.Content.ReadFromJsonAsync<PagedResult<OrderSummaryDto>>())!.Items).Id);
        using var deep = await Client.GetAsync("/api/v1/orders?page=2147483647");
        var empty = (await deep.Content.ReadFromJsonAsync<PagedResult<OrderSummaryDto>>())!;
        Assert.Equal(2, empty.TotalCount); Assert.Empty(empty.Items);
        Assert.NotEqual(adminOrder.CreatedBy, staff.User.Id);
    }
    [Fact]
    public async Task List_and_detail_keep_snapshots_after_product_and_customer_deletion()
    {
        var (customer, product) = await SampleAsync();
        var order = await OrderAsync(customer, product, 2);
        await using var context = Sql.CreateContext();
        var categoryId = await context.Products.Where(item => item.Id == product).Select(item => item.CategoryId).SingleAsync();
        using var update = await Client.PutAsJsonAsync($"/api/v1/products/{product}", new UpdateProductRequest(categoryId, "Renamed", 99));
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var deleteProduct = await Client.DeleteAsync($"/api/v1/products/{product}");
        using var deleteCustomer = await Client.DeleteAsync($"/api/v1/customers/{customer}");
        Assert.Equal(HttpStatusCode.NoContent, deleteProduct.StatusCode); Assert.Equal(HttpStatusCode.NoContent, deleteCustomer.StatusCode);
        Authorize(await LoginAsync("Staff"));
        using var list = await Client.GetAsync($"/api/v1/orders?search=Historical%20item&customerId={customer}&productId={product}");
        var page = (await list.Content.ReadFromJsonAsync<PagedResult<OrderSummaryDto>>())!;
        Assert.Equal(order.Id, Assert.Single(page.Items).Id); Assert.Equal(50, page.Items[0].Total);
        using var detail = await Client.GetAsync($"/api/v1/orders/{order.Id}");
        Assert.Equal("Historical item", (await detail.Content.ReadFromJsonAsync<OrderDto>())!.Lines[0].NameSnapshot);
        using var wrongName = await Client.GetAsync("/api/v1/orders?search=Renamed");
        Assert.Equal(0, (await wrongName.Content.ReadFromJsonAsync<PagedResult<OrderSummaryDto>>())!.TotalCount);
        using var missingProfile = await Client.GetAsync($"/api/v1/customers/{customer}");
        await ProblemAsync(missingProfile, HttpStatusCode.NotFound);
    }
    [Theory]
    [InlineData("page=0")]
    [InlineData("pageSize=101")]
    [InlineData("sort=createdBy")]
    [InlineData("status=Shipped")]
    [InlineData("customerId=0")]
    [InlineData("minTotal=0.5")]
    [InlineData("from=2026-01-02T00:00:00Z&to=2026-01-01T00:00:00Z")]
    [InlineData("minTotal=100&maxTotal=1")]
    public async Task Invalid_query_returns_problem_before_data_access(string query)
    {
        Authorize(await LoginAsync("Staff"));
        using var response = await Client.GetAsync("/api/v1/orders?" + query);
        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.True(problem.TryGetProperty("errors", out _));
    }
    [Fact]
    public async Task List_requires_jwt()
    {
        using var response = await Client.GetAsync("/api/v1/orders");
        await ProblemAsync(response, HttpStatusCode.Unauthorized);
    }
    [Fact]
    public async Task Swagger_documents_list_bounds_filters_and_summary_without_contact_or_full_lines()
    {
        using var response = await Client.GetAsync("/swagger/v1/swagger.json");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var list = root.GetProperty("paths").GetProperty("/api/v1/orders").GetProperty("get");
        Assert.Contains("Admin and Staff", list.GetProperty("description").GetString());
        var parameters = list.GetProperty("parameters").EnumerateArray().ToArray();
        var size = parameters.Single(item => string.Equals(item.GetProperty("name").GetString(), "pageSize", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(100, size.GetProperty("schema").GetProperty("maximum").GetInt32());
        Assert.True(list.GetProperty("responses").TryGetProperty("200", out _));
        var summary = root.GetProperty("components").GetProperty("schemas").GetProperty("OrderSummaryDto").GetProperty("properties");
        Assert.False(summary.TryGetProperty("lines", out _));
        Assert.False(summary.TryGetProperty("email", out _));
        Assert.True(summary.TryGetProperty("lineCount", out _));
    }
    private async Task<(int Customer, int Product)> SampleAsync()
    {
        Authorize(await LoginAsync());
        using var c = await Client.PostAsJsonAsync("/api/v1/customers", new CustomerRequest("Customer"));
        using var category = await Client.PostAsJsonAsync("/api/v1/categories", new CategoryRequest("List fixture"));
        var categoryId = (await category.Content.ReadFromJsonAsync<CategoryDto>())!.Id;
        using var p = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductRequest(categoryId, "HISTORY-ITEM", "Historical item", 25));
        var product = (await p.Content.ReadFromJsonAsync<ProductDto>())!.Id;
        using var receipt = await Client.PostAsJsonAsync("/api/v1/inventory/receipts", new ReceiptRequest(product, 2));
        Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
        return ((await c.Content.ReadFromJsonAsync<CustomerDto>())!.Id, product);
    }
    private async Task<OrderDto> OrderAsync(int customer, int product, int quantity)
    {
        using var response = await Client.PostAsJsonAsync("/api/v1/orders", new CreateOrderRequest(customer, [new(product, quantity)]));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<OrderDto>())!;
    }
}
