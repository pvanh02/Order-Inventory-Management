using OrderInventory.Domain.Catalog;
using OrderInventory.Domain.Inventory;

namespace OrderInventory.Application.Tests.Catalog;

public sealed class CatalogRulesTests
{
    [Fact]
    public void Product_normalizes_sku_and_metadata_updates_preserve_it()
    {
        var product = Product.Create(1, " coffee-01 ", "Coffee", 25000, null, DateTimeOffset.UtcNow);
        product.Update(2, "New coffee", 30000, "Updated description");
        Assert.Equal("COFFEE-01", product.Sku);
        Assert.Equal(2, product.CategoryId);
        Assert.Equal(30000m, product.UnitPrice);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(0.5)]
    [InlineData(1000000000000000000)]
    public void Price_must_be_positive_whole_vnd_within_storage_bounds(decimal price) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Product.Create(1, "SKU-1", "Name", price, null, DateTimeOffset.UtcNow));

    [Theory]
    [InlineData("")]
    [InlineData("SKU WITH SPACE")]
    [InlineData("-SKU")]
    [InlineData("SẢN-PHẨM")]
    public void Invalid_skus_are_rejected(string sku) =>
        Assert.Throws<ArgumentException>(() => Product.Create(1, sku, "Name", 1, null, DateTimeOffset.UtcNow));

    [Fact]
    public void New_balance_is_zero_and_soft_deletion_is_repeatable()
    {
        var balance = InventoryBalance.Create(7);
        var category = Category.Create("Category", null, DateTimeOffset.UtcNow);
        category.Delete();
        category.Delete();
        Assert.Equal(7, balance.ProductId);
        Assert.Equal(0, balance.OnHand);
        Assert.True(category.IsDeleted);
    }

    [Fact]
    public void Movement_records_signed_delta_actual_balance_actor_and_time()
    {
        var now = DateTimeOffset.UtcNow;
        var movement = InventoryMovement.Create(7, -3, 9, MovementType.Adjustment, 5, "Count correction", now);
        Assert.Equal(-3, movement.Delta);
        Assert.Equal(9, movement.BalanceAfter);
        Assert.Equal(5, movement.ActorId);
        Assert.Equal(now, movement.OccurredAt);
    }

    [Theory]
    [InlineData(0, 0, MovementType.Receipt, "reason")]
    [InlineData(-1, 0, MovementType.Receipt, "reason")]
    [InlineData(1, -1, MovementType.Receipt, "reason")]
    [InlineData(1, 1, MovementType.Adjustment, " ")]
    public void Invalid_movement_is_rejected(int delta, int balance, MovementType type, string reason) =>
        Assert.ThrowsAny<ArgumentException>(() => InventoryMovement.Create(1, delta, balance, type, 1, reason, DateTimeOffset.UtcNow));
}
