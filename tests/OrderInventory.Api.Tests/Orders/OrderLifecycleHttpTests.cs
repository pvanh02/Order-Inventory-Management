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
using OrderInventory.Domain.Orders;

namespace OrderInventory.Api.Tests.Orders;

public sealed class OrderLifecycleHttpTests : ApiTestBase
{
    [Fact]
    public async Task Staff_completes_own_order_and_admin_repeat_keeps_original_audit_stock_and_history()
    {
        var (customer, product) = await SampleAsync();
        var staff = await LoginAsync("Staff"); Authorize(staff);
        var order = await CreateOrderAsync(customer, product);
        using var response = await Client.PostAsJsonAsync($"/api/v1/orders/{order.Id}/complete", new { completedBy = int.MaxValue, completedAt = "2000-01-01T00:00:00Z", status = "Cancelled", quantity = 99 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var completed = (await response.Content.ReadFromJsonAsync<OrderDto>())!;
        Assert.Equal("Completed", completed.Status); Assert.Equal(staff.User.Id, completed.CompletedBy); Assert.NotNull(completed.CompletedAt);
        Assert.True(completed.CompletedAt >= order.CreatedAt); Assert.Null(completed.CancelledAt);
        Authorize(await LoginAsync());
        using var repeat = await Client.PostAsync($"/api/v1/orders/{order.Id}/complete", null);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equivalent(completed, (await repeat.Content.ReadFromJsonAsync<OrderDto>())!, strict: true);
        using var list = await Client.GetAsync($"/api/v1/orders?status=completed&productId={product}");
        var page = (await list.Content.ReadFromJsonAsync<PagedResult<OrderSummaryDto>>())!;
        Assert.Equal("Completed", Assert.Single(page.Items).Status); Assert.Equal(1, page.TotalCount);
        using var detail = await Client.GetAsync($"/api/v1/orders/{order.Id}");
        Assert.Equivalent(completed, (await detail.Content.ReadFromJsonAsync<OrderDto>())!, strict: true);
        await using var verify = Sql.CreateContext();
        Assert.Equal(0, (await verify.InventoryBalances.SingleAsync()).OnHand); Assert.Equal(2, await verify.InventoryMovements.CountAsync());
    }
    [Fact]
    public async Task Staff_nonowner_receives_403_before_and_after_completion_but_can_still_read()
    {
        var (customer, product) = await SampleAsync();
        var order = await CreateOrderAsync(customer, product);
        Authorize(await LoginAsync("Staff"));
        using var forbidden = await Client.PostAsync($"/api/v1/orders/{order.Id}/complete", null);
        await ProblemAsync(forbidden, HttpStatusCode.Forbidden);
        using var read = await Client.GetAsync($"/api/v1/orders/{order.Id}");
        Assert.Equal("Pending", (await read.Content.ReadFromJsonAsync<OrderDto>())!.Status);
        Authorize(await LoginAsync());
        using var complete = await Client.PostAsync($"/api/v1/orders/{order.Id}/complete", null);
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        Authorize(await LoginAsync("Staff"));
        using var repeated = await Client.PostAsync($"/api/v1/orders/{order.Id}/complete", null);
        await ProblemAsync(repeated, HttpStatusCode.Forbidden);
    }
    [Fact]
    public async Task Admin_can_complete_staff_order_without_changing_creator()
    {
        var (customer, product) = await SampleAsync();
        var staff = await LoginAsync("Staff"); Authorize(staff);
        var order = await CreateOrderAsync(customer, product);
        var admin = await LoginAsync(); Authorize(admin);
        using var complete = await Client.PostAsync($"/api/v1/orders/{order.Id}/complete", null);
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        var result = (await complete.Content.ReadFromJsonAsync<OrderDto>())!;
        Assert.Equal(staff.User.Id, result.CreatedBy); Assert.Equal(admin.User.Id, result.CompletedBy);
    }
    [Fact]
    public async Task Missing_order_returns_problem_404()
    {
        Authorize(await LoginAsync("Staff"));
        using var missing = await Client.PostAsync("/api/v1/orders/2147483647/complete", null);
        await ProblemAsync(missing, HttpStatusCode.NotFound);
    }
    [Fact]
    public async Task Completion_requires_jwt()
    {
        using var response = await Client.PostAsync("/api/v1/orders/1/complete", null);
        await ProblemAsync(response, HttpStatusCode.Unauthorized);
    }
    [Fact]
    public async Task Disabled_account_cannot_complete_with_previously_issued_token()
    {
        var (customer, product) = await SampleAsync();
        var staff = await LoginAsync("Staff"); Authorize(staff);
        var order = await CreateOrderAsync(customer, product);
        Authorize(await LoginAsync());
        using var disable = await Client.PatchAsJsonAsync($"/api/v1/users/{staff.User.Id}/active", new { isActive = false });
        Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
        Authorize(staff);
        using var response = await Client.PostAsync($"/api/v1/orders/{order.Id}/complete", null);
        await ProblemAsync(response, HttpStatusCode.Unauthorized);
        await using var verify = Sql.CreateContext();
        Assert.Equal(OrderStatus.Pending, (await verify.Orders.SingleAsync()).Status);
    }
    [Fact]
    public async Task Swagger_exposes_completion_contract_and_audit_field_without_body()
    {
        using var spec = await Client.GetAsync("/swagger/v1/swagger.json");
        using var document = JsonDocument.Parse(await spec.Content.ReadAsStringAsync());
        var operation = document.RootElement.GetProperty("paths").GetProperty("/api/v1/orders/{id}/complete").GetProperty("post");
        Assert.Contains("only orders they created", operation.GetProperty("description").GetString());
        Assert.True(operation.GetProperty("responses").TryGetProperty("200", out _));
        Assert.True(operation.GetProperty("responses").TryGetProperty("503", out _));
        Assert.False(operation.TryGetProperty("requestBody", out _));
        Assert.True(document.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("OrderDto").GetProperty("properties").TryGetProperty("completedBy", out _));
    }
    private async Task<(int Customer, int Product)> SampleAsync()
    {
        return await SetupSampleAsync();
    }
    [Fact]
    public async Task Staff_cancel_restores_deleted_product_and_repeat_preserves_original_audit_reason()
    {
        var (customer,product)=await SampleAsync();var staff=await LoginAsync("Staff");Authorize(staff);
        var order=await CreateOrderAsync(customer,product);
        Authorize(await LoginAsync());
        using var deleted=await Client.DeleteAsync($"/api/v1/products/{product}");Assert.Equal(HttpStatusCode.NoContent,deleted.StatusCode);
        using var deletedCustomer=await Client.DeleteAsync($"/api/v1/customers/{customer}");Assert.Equal(HttpStatusCode.NoContent,deletedCustomer.StatusCode);
        Authorize(staff);
        using var response=await Client.PostAsJsonAsync($"/api/v1/orders/{order.Id}/cancel",new {reason="  Original  ",cancelledBy=int.MaxValue,quantity=999});
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);var cancelled=(await response.Content.ReadFromJsonAsync<OrderDto>())!;
        Assert.Equal("Cancelled",cancelled.Status);Assert.Equal(staff.User.Id,cancelled.CancelledBy);Assert.Equal("Original",cancelled.CancellationReason);Assert.NotNull(cancelled.CancelledAt);
        Authorize(await LoginAsync());
        using var repeat=await Client.PostAsJsonAsync($"/api/v1/orders/{order.Id}/cancel",new CancelOrderRequest("Different"));
        Assert.Equal(HttpStatusCode.OK,repeat.StatusCode);Assert.Equivalent(cancelled,(await repeat.Content.ReadFromJsonAsync<OrderDto>())!,strict:true);
        using var incompatible=await Client.PostAsync($"/api/v1/orders/{order.Id}/complete",null);await ProblemAsync(incompatible,HttpStatusCode.Conflict);
        using var history=await Client.GetAsync($"/api/v1/inventory/movements?type=CancellationReturn&productId={product}");
        var returned=Assert.Single((await history.Content.ReadFromJsonAsync<PagedResult<MovementDto>>())!.Items);
        Assert.Equal("CancellationReturn",returned.Type);Assert.Equal(2,returned.Delta);Assert.Equal(2,returned.BalanceAfter);
        using var list=await Client.GetAsync($"/api/v1/orders?status=cancelled&productId={product}");Assert.Equal(order.Id,Assert.Single((await list.Content.ReadFromJsonAsync<PagedResult<OrderSummaryDto>>())!.Items).Id);
        await using var verify=Sql.CreateContext();Assert.Equal(2,(await verify.InventoryBalances.SingleAsync()).OnHand);Assert.Equal(3,await verify.InventoryMovements.CountAsync());
    }
    [Fact]
    public async Task Staff_cannot_cancel_other_order_and_completed_order_conflicts()
    {
        var (customer,product)=await SampleAsync();var order=await CreateOrderAsync(customer,product);
        Authorize(await LoginAsync("Staff"));
        using var forbidden=await Client.PostAsJsonAsync($"/api/v1/orders/{order.Id}/cancel",new CancelOrderRequest());await ProblemAsync(forbidden,HttpStatusCode.Forbidden);
        using var read=await Client.GetAsync($"/api/v1/orders/{order.Id}");Assert.Equal(HttpStatusCode.OK,read.StatusCode);
        Authorize(await LoginAsync());using var complete=await Client.PostAsync($"/api/v1/orders/{order.Id}/complete",null);Assert.Equal(HttpStatusCode.OK,complete.StatusCode);
        using var conflict=await Client.PostAsJsonAsync($"/api/v1/orders/{order.Id}/cancel",new CancelOrderRequest());await ProblemAsync(conflict,HttpStatusCode.Conflict);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancellation_reason_optional_but_bounded(bool tooLong)
    {
        var (customer,product)=await SampleAsync();var order=await CreateOrderAsync(customer,product);
        using var response=await Client.PostAsJsonAsync($"/api/v1/orders/{order.Id}/cancel",new CancelOrderRequest(tooLong?new string('x',513):"  "));
        if(tooLong){await ProblemAsync(response,HttpStatusCode.BadRequest);await using var verify=Sql.CreateContext();Assert.Equal(OrderStatus.Pending,(await verify.Orders.SingleAsync()).Status);}
        else {Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.Null((await response.Content.ReadFromJsonAsync<OrderDto>())!.CancellationReason);}
    }
    [Fact]
    public async Task Cancel_auth_missing_resource_and_schema()
    {
        using var anonymous=await Client.PostAsJsonAsync("/api/v1/orders/1/cancel",new CancelOrderRequest());await ProblemAsync(anonymous,HttpStatusCode.Unauthorized);
        Authorize(await LoginAsync());using var missing=await Client.PostAsJsonAsync("/api/v1/orders/2147483647/cancel",new CancelOrderRequest());await ProblemAsync(missing,HttpStatusCode.NotFound);
        using var spec=await Client.GetAsync("/swagger/v1/swagger.json");using var json=JsonDocument.Parse(await spec.Content.ReadAsStringAsync());
        Assert.True(json.RootElement.GetProperty("paths").TryGetProperty("/api/v1/orders/{id}/cancel",out _));
        Assert.Equal(512,json.RootElement.GetProperty("components").GetProperty("schemas").GetProperty("CancelOrderRequest").GetProperty("properties").GetProperty("reason").GetProperty("maxLength").GetInt32());
    }
    private async Task<(int Customer, int Product)> SetupSampleAsync()
    {
        Authorize(await LoginAsync());
        using var customer = await Client.PostAsJsonAsync("/api/v1/customers", new CustomerRequest("Lifecycle customer"));
        using var category = await Client.PostAsJsonAsync("/api/v1/categories", new CategoryRequest("Lifecycle"));
        var categoryId = (await category.Content.ReadFromJsonAsync<CategoryDto>())!.Id;
        using var product = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductRequest(categoryId, "COMPLETE-ITEM", "Item", 25));
        var productId = (await product.Content.ReadFromJsonAsync<ProductDto>())!.Id;
        using var receipt = await Client.PostAsJsonAsync("/api/v1/inventory/receipts", new ReceiptRequest(productId, 2));
        Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
        return ((await customer.Content.ReadFromJsonAsync<CustomerDto>())!.Id, productId);
    }
    private async Task<OrderDto> CreateOrderAsync(int customer, int product)
    {
        using var created = await Client.PostAsJsonAsync("/api/v1/orders", new CreateOrderRequest(customer, [new(product, 2)]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<OrderDto>())!;
    }
}
