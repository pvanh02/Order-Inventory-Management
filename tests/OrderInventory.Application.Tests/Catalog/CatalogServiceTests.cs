using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Inventory;
using OrderInventory.Domain.Catalog;
using OrderInventory.Domain.Identity;
using OrderInventory.Domain.Inventory;

namespace OrderInventory.Application.Tests.Catalog;

public sealed class CatalogServiceTests
{
    private static readonly Actor Admin = new(1, UserRole.Admin);
    private static readonly Actor Staff = new(2, UserRole.Staff);
    private readonly CatalogFake data = new();
    private CatalogService Catalog => new(data, TimeProvider.System);
    private InventoryService Inventory => new(data, data, data, TimeProvider.System);

    [Theory]
    [InlineData("category-create")]
    [InlineData("category-update")]
    [InlineData("category-delete")]
    [InlineData("product-create")]
    [InlineData("product-update")]
    [InlineData("product-delete")]
    [InlineData("adjust")]
    public async Task Staff_cannot_mutate_catalog_or_adjust_stock(string operation)
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => Invoke(operation, Staff));
        Assert.Empty(data.Events);
    }

    [Fact]
    public async Task Create_product_creates_zero_balance_before_committing()
    {
        var product = await Catalog.CreateProductAsync(Admin, new(1, " sku ", "Product", 12000), default);
        Assert.Equal("SKU", product.Sku);
        Assert.Equal(0, product.OnHand);
        Assert.Equal(new[] { "begin", "product", "save", "balance", "save", "commit", "dispose" }, data.Events);
    }

    [Fact]
    public async Task Failure_to_save_balance_does_not_commit_the_product_transaction()
    {
        data.FailSaveNumber = 2;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Catalog.CreateProductAsync(Admin, new(1, "sku", "Product", 1), default));
        Assert.DoesNotContain("commit", data.Events);
        Assert.Equal("dispose", data.Events[^1]);
    }

    [Theory]
    [InlineData("duplicate", "duplicate_sku")]
    [InlineData("category-delete", "category_not_empty")]
    [InlineData("product-delete", "stock_remaining")]
    [InlineData("sku-change", "sku_immutable")]
    public async Task Catalog_policies_fail_without_commit(string scenario, string code)
    {
        data.SkuExists = scenario == "duplicate";
        data.HasProducts = scenario == "category-delete";
        data.OnHand = scenario == "product-delete" ? 1 : 0;
        var error = await Assert.ThrowsAsync<ConflictException>(() => scenario switch
        {
            "duplicate" => Catalog.CreateProductAsync(Admin, new(1, "sku", "Name", 1), default),
            "category-delete" => Catalog.DeleteCategoryAsync(Admin, 1, default),
            "product-delete" => Catalog.DeleteProductAsync(Admin, 1, default),
            _ => Catalog.UpdateProductAsync(Admin, 1, new(1, "Name", 1, Sku: "different"), default)
        });
        Assert.Equal(code, error.Code);
        Assert.DoesNotContain("commit", data.Events);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Invalid_receipt_does_not_start_a_transaction(int quantity)
    {
        await Assert.ThrowsAsync<ValidationException>(() => Inventory.ReceiveAsync(Staff, new(1, quantity), default));
        Assert.Empty(data.Events);
    }

    [Theory]
    [InlineData(0, "Count")]
    [InlineData(int.MinValue, "Count")]
    [InlineData(1, " ")]
    public async Task Invalid_adjustment_does_not_start_a_transaction(int delta, string reason)
    {
        await Assert.ThrowsAsync<ValidationException>(() => Inventory.AdjustAsync(Admin, new(1, delta, reason), default));
        Assert.Empty(data.Events);
    }

    [Fact]
    public async Task Staff_receipt_uses_trusted_actor_and_commits_after_movement_save()
    {
        var result = await Inventory.ReceiveAsync(Staff, new(1, 3, " Delivery "), default);
        Assert.Equal(Staff.UserId, data.LastChange!.ActorId);
        Assert.Equal("Delivery", data.LastChange.Reason);
        Assert.Equal(3, result.Delta);
        Assert.Equal(new[] { "begin", "write", "save", "commit", "dispose" }, data.Events);
    }

    [Fact]
    public async Task Movement_save_failure_never_commits()
    {
        data.FailSaveNumber = 1;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Inventory.ReceiveAsync(Admin, new(1, 3), default));
        Assert.DoesNotContain("commit", data.Events);
        Assert.Equal("dispose", data.Events[^1]);
    }

    [Theory]
    [InlineData("page")]
    [InlineData("size")]
    [InlineData("sort")]
    [InlineData("price")]
    [InlineData("interval")]
    [InlineData("type")]
    public async Task Invalid_query_contracts_are_rejected_before_accessing_the_store(string invalid)
    {
        await Assert.ThrowsAsync<ValidationException>(() => invalid switch
        {
            "page" => Catalog.ListProductsAsync(Staff, new() { Page = 0 }, default),
            "size" => Inventory.ListAsync(Staff, new() { PageSize = 101 }, default),
            "sort" => Catalog.ListProductsAsync(Staff, new() { Sort = "name; DROP TABLE Products" }, default),
            "price" => Catalog.ListProductsAsync(Staff, new() { MinPrice = 50, MaxPrice = 20 }, default),
            "interval" => Inventory.MovementsAsync(Staff, new() { From = DateTimeOffset.UnixEpoch, To = DateTimeOffset.UnixEpoch }, default),
            _ => Inventory.MovementsAsync(Staff, new() { Type = "1" }, default)
        });
        Assert.Empty(data.Events);
    }

    private Task Invoke(string operation, Actor actor) => operation switch
    {
        "category-create" => Catalog.CreateCategoryAsync(actor, new("Name"), default),
        "category-update" => Catalog.UpdateCategoryAsync(actor, 1, new("Name"), default),
        "category-delete" => Catalog.DeleteCategoryAsync(actor, 1, default),
        "product-create" => Catalog.CreateProductAsync(actor, new(1, "sku", "Name", 1), default),
        "product-update" => Catalog.UpdateProductAsync(actor, 1, new(1, "Name", 1), default),
        "product-delete" => Catalog.DeleteProductAsync(actor, 1, default),
        _ => Inventory.AdjustAsync(actor, new(1, 1, "Count"), default)
    };
}

internal sealed class CatalogFake : ICatalogData, IInventoryWriter, IInventoryData
{
    public List<string> Events { get; } = [];
    public Category Category { get; } = Category.Create("Category", null, DateTimeOffset.UnixEpoch);
    public Product Product { get; private set; } = Product.Create(1, "sku", "Name", 1, null, DateTimeOffset.UnixEpoch);
    public int OnHand { get; set; }
    public bool SkuExists { get; set; }
    public bool HasProducts { get; set; }
    public int? FailSaveNumber { get; set; }
    private int saveNumber;
    public StockChange? LastChange { get; private set; }
    public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
    { Events.Add("begin"); return Task.FromResult<IUnitOfWorkTransaction>(new Transaction(Events)); }
    public Task<Category?> FindCategoryAsync(int id, bool forUpdate, CancellationToken cancellationToken) => Task.FromResult<Category?>(Category);
    public Task<Product?> FindProductAsync(int id, bool forUpdate, CancellationToken cancellationToken) => Task.FromResult<Product?>(Product);
    public Task<bool> SkuExistsAsync(string sku, CancellationToken cancellationToken) => Task.FromResult(SkuExists);
    public Task<bool> CategoryHasProductsAsync(int id, CancellationToken cancellationToken) => Task.FromResult(HasProducts);
    public Task<int> ReadOnHandAsync(int id, CancellationToken cancellationToken) => Task.FromResult(OnHand);
    public void Add(Category category) { Events.Add("category"); category.Id = 1; }
    public void Add(Product product) { Events.Add("product"); product.Id = 1; Product = product; }
    public void Add(InventoryBalance balance) => Events.Add("balance");
    public Task SaveChangesAsync(CancellationToken cancellationToken)
    { Events.Add("save"); return ++saveNumber == FailSaveNumber ? Task.FromException(new InvalidOperationException("Injected save failure")) : Task.CompletedTask; }
    public Task<ProductDto?> ReadProductAsync(int id, CancellationToken cancellationToken) => Task.FromResult<ProductDto?>(new(id, Product.CategoryId, Product.Sku, Product.Name, Product.Description, Product.UnitPrice, OnHand, Product.CreatedAt));
    public int CategoryListCalls { get; private set; }
    public Task<PagedResult<CategoryDto>> ListCategoriesAsync(CategoryListQuery query, CancellationToken cancellationToken)
    { CategoryListCalls++; return Task.FromResult(new PagedResult<CategoryDto>([new(1, Category.Name, null, Category.CreatedAt)], query.Page, query.PageSize, 1)); }
    public Task<PagedResult<ProductDto>> ListProductsAsync(ProductListQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<PagedResult<InventoryDto>> ListAsync(InventoryListQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<PagedResult<MovementDto>> MovementsAsync(MovementListQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<InventoryMovement> ApplyAsync(StockChange change, CancellationToken cancellationToken)
    {
        Events.Add("write"); LastChange = change;
        var movement = InventoryMovement.Create(change.ProductId, change.Delta, OnHand + change.Delta, change.Type, change.ActorId, change.Reason, change.OccurredAt);
        movement.Id = 1;
        return Task.FromResult(movement);
    }
    public Task<MovementDto> ReadMovementAsync(long id, CancellationToken cancellationToken) => Task.FromResult(new MovementDto(id, 1, Product.Sku, Product.Name, false,
        LastChange!.Delta, OnHand + LastChange.Delta, LastChange.Type.ToString(), LastChange.ActorId, LastChange.Reason, LastChange.OccurredAt));
    private sealed class Transaction(List<string> events) : IUnitOfWorkTransaction
    {
        public Task CommitAsync(CancellationToken cancellationToken) { events.Add("commit"); return Task.CompletedTask; }
        public ValueTask DisposeAsync() { events.Add("dispose"); return ValueTask.CompletedTask; }
    }
}
