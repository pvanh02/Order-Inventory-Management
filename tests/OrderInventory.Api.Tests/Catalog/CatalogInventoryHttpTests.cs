using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OrderInventory.Api.Tests.Identity;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Common;
using OrderInventory.Application.Inventory;

namespace OrderInventory.Api.Tests.Catalog;

public sealed class CatalogInventoryHttpTests : ApiTestBase
{
    [Fact]
    public async Task Catalog_openapi_contract_documents_integer_quantities_whole_vnd_and_request_limits()
    {
        using var response = await Client.GetAsync("/swagger/v1/swagger.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        Assert.Contains("whole VND", root.GetProperty("info").GetProperty("description").GetString());
        var schemas = root.GetProperty("components").GetProperty("schemas");
        var quantity = schemas.GetProperty("ReceiptRequest").GetProperty("properties").GetProperty("quantity");
        Assert.Equal("integer", quantity.GetProperty("type").GetString());
        Assert.Equal(1, quantity.GetProperty("minimum").GetInt32());
        Assert.Equal(1m, schemas.GetProperty("CreateProductRequest").GetProperty("properties").GetProperty("unitPrice").GetProperty("minimum").GetDecimal());
        Assert.Contains(schemas.GetProperty("AdjustmentRequest").GetProperty("required").EnumerateArray(), item => item.GetString() == "reason");
        Assert.False(schemas.GetProperty("ProductDto").GetProperty("properties").TryGetProperty("rowVersion", out _));
        Assert.True(root.GetProperty("paths").TryGetProperty("/api/v1/inventory/movements", out _));
    }

    [Fact]
    public async Task Staff_receipt_and_admin_adjustment_are_visible_in_balances_and_history_with_trusted_actors()
    {
        var product = await SampleAsync();
        var staff = await LoginAsync("Staff");
        Authorize(staff);
        using var receipt = await Client.PostAsJsonAsync("/api/v1/inventory/receipts", new { productId = product.Id, quantity = 5, actorId = int.MaxValue });
        Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
        var received = (await receipt.Content.ReadFromJsonAsync<MovementDto>())!;
        Assert.Equal(staff.User.Id, received.ActorId);
        Assert.Equal(5, received.BalanceAfter);
        using var inventory = await Client.GetAsync($"/api/v1/inventory?productId={product.Id}&inStock=true&sort=-onHand");
        Assert.Equal(5, Assert.Single((await inventory.Content.ReadFromJsonAsync<PagedResult<InventoryDto>>())!.Items).OnHand);

        Authorize(await LoginAsync());
        using var adjustment = await Client.PostAsJsonAsync("/api/v1/inventory/adjustments", new AdjustmentRequest(product.Id, -2, "Count correction"));
        Assert.Equal(HttpStatusCode.OK, adjustment.StatusCode);
        Assert.Equal(3, (await adjustment.Content.ReadFromJsonAsync<MovementDto>())!.BalanceAfter);
        Authorize(staff);
        using var history = await Client.GetAsync($"/api/v1/inventory/movements?productId={product.Id}&sort=id");
        Assert.Equal(HttpStatusCode.OK, history.StatusCode);
        var movements = (await history.Content.ReadFromJsonAsync<PagedResult<MovementDto>>())!.Items;
        Assert.Equal(new[] { 5, -2 }, movements.Select(item => item.Delta));
        Assert.Equal(new[] { 5, 3 }, movements.Select(item => item.BalanceAfter));
        using var actorHistory = await Client.GetAsync($"/api/v1/inventory/movements?productId={product.Id}&actorId={staff.User.Id}&type=Receipt");
        var actorRows = (await actorHistory.Content.ReadFromJsonAsync<PagedResult<MovementDto>>())!;
        Assert.Equal(1, actorRows.TotalCount);
        Assert.Equal(staff.User.Id, Assert.Single(actorRows.Items).ActorId);
        using var productRead = await Client.GetAsync($"/api/v1/products/{product.Id}");
        Assert.Equal(3, (await productRead.Content.ReadFromJsonAsync<ProductDto>())!.OnHand);
    }

    [Theory]
    [InlineData("POST", "/api/v1/categories")]
    [InlineData("PUT", "/api/v1/categories/1")]
    [InlineData("DELETE", "/api/v1/categories/1")]
    [InlineData("POST", "/api/v1/products")]
    [InlineData("PUT", "/api/v1/products/1")]
    [InlineData("DELETE", "/api/v1/products/1")]
    [InlineData("POST", "/api/v1/inventory/adjustments")]
    public async Task Staff_mutations_are_forbidden_before_validation_and_do_not_change_catalog(string method, string path)
    {
        Authorize(await LoginAsync("Staff"));
        using var request = JsonRequest(new HttpMethod(method), path, new { });
        using var response = await Client.SendAsync(request);
        await ProblemAsync(response, HttpStatusCode.Forbidden);
        await using var verify = Sql.CreateContext();
        Assert.Equal(0, await verify.Products.CountAsync());
        Assert.Equal(0, await verify.Categories.CountAsync());
        Assert.Equal(0, await verify.InventoryMovements.CountAsync());
    }

    [Theory]
    [InlineData("/api/v1/categories")]
    [InlineData("/api/v1/products")]
    [InlineData("/api/v1/inventory")]
    [InlineData("/api/v1/inventory/movements")]
    public async Task Catalog_and_inventory_reads_require_real_jwt(string path)
    {
        using var response = await Client.GetAsync(path);
        await ProblemAsync(response, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Soft_delete_is_repeatable_blocks_remaining_stock_and_keeps_history_and_sku_reserved()
    {
        var product = await SampleAsync();
        using (var notEmpty = await Client.DeleteAsync($"/api/v1/categories/{product.CategoryId}"))
            await ProblemAsync(notEmpty, HttpStatusCode.Conflict);
        using (var receipt = await Client.PostAsJsonAsync("/api/v1/inventory/receipts", new ReceiptRequest(product.Id, 2)))
            Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
        using (var hasStock = await Client.DeleteAsync($"/api/v1/products/{product.Id}"))
            await ProblemAsync(hasStock, HttpStatusCode.Conflict);
        using (var adjustment = await Client.PostAsJsonAsync("/api/v1/inventory/adjustments", new AdjustmentRequest(product.Id, -2, "Closing count")))
            Assert.Equal(HttpStatusCode.OK, adjustment.StatusCode);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var deleted = await Client.DeleteAsync($"/api/v1/products/{product.Id}");
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }
        using (var missing = await Client.GetAsync($"/api/v1/products/{product.Id}")) await ProblemAsync(missing, HttpStatusCode.NotFound);
        using (var list = await Client.GetAsync("/api/v1/products"))
            Assert.Equal(0, (await list.Content.ReadFromJsonAsync<PagedResult<ProductDto>>())!.TotalCount);
        using (var history = await Client.GetAsync($"/api/v1/inventory/movements?productId={product.Id}"))
        {
            var rows = (await history.Content.ReadFromJsonAsync<PagedResult<MovementDto>>())!;
            Assert.Equal(2, rows.TotalCount);
            Assert.All(rows.Items, item => Assert.True(item.ProductIsDeleted));
        }
        using (var duplicate = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductRequest(product.CategoryId, product.Sku.ToLowerInvariant(), "Duplicate", 1)))
        {
            var problem = await ProblemAsync(duplicate, HttpStatusCode.Conflict);
            Assert.Equal("duplicate_sku", problem.GetProperty("errorCode").GetString());
        }
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var categoryDeleted = await Client.DeleteAsync($"/api/v1/categories/{product.CategoryId}");
            Assert.Equal(HttpStatusCode.NoContent, categoryDeleted.StatusCode);
        }
    }

    [Fact]
    public async Task Metadata_updates_cannot_change_sku_or_directly_set_stock()
    {
        var product = await SampleAsync();
        using (var changedSku = await Client.PutAsJsonAsync($"/api/v1/products/{product.Id}", new UpdateProductRequest(product.CategoryId, "Wrong", 1, Sku: "NEW-SKU")))
        {
            var problem = await ProblemAsync(changedSku, HttpStatusCode.Conflict);
            Assert.Equal("sku_immutable", problem.GetProperty("errorCode").GetString());
        }
        using var updated = await Client.PutAsJsonAsync($"/api/v1/products/{product.Id}", new
        { product.CategoryId, name = "Updated product", unitPrice = 30000, sku = product.Sku.ToLowerInvariant(), onHand = 999 });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var result = (await updated.Content.ReadFromJsonAsync<ProductDto>())!;
        Assert.Equal(product.Sku, result.Sku);
        Assert.Equal("Updated product", result.Name);
        Assert.Equal(0, result.OnHand);
        using var category = await Client.PutAsJsonAsync($"/api/v1/categories/{product.CategoryId}", new CategoryRequest("Updated category", "Description"));
        Assert.Equal(HttpStatusCode.OK, category.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/products?page=0")]
    [InlineData("/api/v1/products?sort=DROP")]
    [InlineData("/api/v1/products?minPrice=10&maxPrice=1")]
    [InlineData("/api/v1/inventory?pageSize=101")]
    [InlineData("/api/v1/inventory/movements?type=1")]
    public async Task Invalid_query_returns_validation_problem(string path)
    {
        Authorize(await LoginAsync("Staff"));
        using var response = await Client.GetAsync(path);
        var problem = await ProblemAsync(response, HttpStatusCode.BadRequest);
        Assert.True(problem.GetProperty("errors").EnumerateObject().Any());
    }

    [Fact]
    public async Task Fractional_quantity_and_price_zero_delta_and_missing_reason_never_mutate_stock()
    {
        var product = await SampleAsync();
        foreach (var body in new object[] { new { productId = product.Id, quantity = 1.5 }, new { productId = product.Id, quantity = 0 } })
        {
            using var response = await Client.PostAsJsonAsync("/api/v1/inventory/receipts", body);
            await ProblemAsync(response, HttpStatusCode.BadRequest);
        }
        foreach (var body in new[] { new AdjustmentRequest(product.Id, 0, "Count"), new AdjustmentRequest(product.Id, 1, " ") })
        {
            using var response = await Client.PostAsJsonAsync("/api/v1/inventory/adjustments", body);
            await ProblemAsync(response, HttpStatusCode.BadRequest);
        }
        using (var price = await Client.PutAsJsonAsync($"/api/v1/products/{product.Id}", new UpdateProductRequest(product.CategoryId, "Invalid price", 1.5m)))
            await ProblemAsync(price, HttpStatusCode.BadRequest);
        using (var insufficient = await Client.PostAsJsonAsync("/api/v1/inventory/adjustments", new AdjustmentRequest(product.Id, -1, "Count")))
        {
            var problem = await ProblemAsync(insufficient, HttpStatusCode.Conflict);
            Assert.Equal("insufficient_stock", problem.GetProperty("errorCode").GetString());
        }
        await using var verify = Sql.CreateContext();
        Assert.Equal(0, await verify.InventoryMovements.CountAsync());
        Assert.Equal(0, await verify.InventoryBalances.Where(item => item.ProductId == product.Id).Select(item => item.OnHand).SingleAsync());
    }

    private async Task<ProductDto> SampleAsync()
    {
        Authorize(await LoginAsync());
        using var categoryResponse = await Client.PostAsJsonAsync("/api/v1/categories", new CategoryRequest("Beverages"));
        Assert.Equal(HttpStatusCode.Created, categoryResponse.StatusCode);
        var category = (await categoryResponse.Content.ReadFromJsonAsync<CategoryDto>())!;
        using var productResponse = await Client.PostAsJsonAsync("/api/v1/products", new { categoryId = category.Id, sku = " coffee-01 ", name = "Coffee", unitPrice = 25000, onHand = 100 });
        Assert.Equal(HttpStatusCode.Created, productResponse.StatusCode);
        var product = (await productResponse.Content.ReadFromJsonAsync<ProductDto>())!;
        Assert.Equal("COFFEE-01", product.Sku);
        Assert.Equal(0, product.OnHand);
        Assert.EndsWith($"/api/v1/products/{product.Id}", productResponse.Headers.Location?.ToString());
        return product;
    }
}
