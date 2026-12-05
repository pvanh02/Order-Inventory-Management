using OrderInventory.Application.Common;
using OrderInventory.Application.Orders;
using OrderInventory.Domain.Catalog;
using OrderInventory.Domain.Orders;

namespace OrderInventory.Application.Tests.Orders;

public sealed class OrderPolicyTests
{
    [Fact]
    public void Duplicate_lines_merge_and_sort_before_stock_writes()
    {
        var lines = OrderPricingPolicy.Normalize(new(1, [new(2, 1), new(1, 2), new(2, 3)]));
        Assert.Equal(new[] { 1, 2 }, lines.Select(line => line.ProductId));
        Assert.Equal(new[] { 2, 4 }, lines.Select(line => line.Quantity));
    }
    [Theory]
    [InlineData("customer")]
    [InlineData("empty")]
    [InlineData("null")]
    [InlineData("null-line")]
    [InlineData("quantity")]
    [InlineData("product")]
    [InlineData("overflow")]
    [InlineData("limit")]
    public void Invalid_requests_are_rejected(string scenario)
    {
        var request = scenario switch
        {
            "customer" => new CreateOrderRequest(0, [new(1, 1)]),
            "empty" => new(1, []), "null" => new(1, null), "null-line" => new(1, [null!]),
            "quantity" => new(1, [new(1, 0)]), "product" => new(1, [new(0, 1)]),
            "overflow" => new(1, [new(1, int.MaxValue), new(1, 1)]),
            _ => new(1, Enumerable.Repeat(new OrderLineRequest(1, 1), 101).ToArray())
        };
        Assert.Throws<ValidationException>(() => OrderPricingPolicy.Normalize(request));
    }
    [Fact]
    public void Snapshot_totals_are_whole_vnd_and_reject_line_and_order_overflow()
    {
        Product Product(int id, decimal price) { var p = Domain.Catalog.Product.Create(1, "SKU" + id, "Original", price, null, DateTimeOffset.UnixEpoch); p.Id = id; return p; }
        var product = Product(1, 25);
        var line = OrderLine.Create(product, 3);
        product.Update(1, "Changed", 30, null);
        var order = Order.Create(1, 2, DateTimeOffset.UnixEpoch, [line]);
        Assert.Equal(75, order.Total);
        Assert.Equal("Original", line.NameSnapshot);
        Assert.Equal(25, line.UnitPriceSnapshot);
        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.Null(order.CompletedAt);
        Assert.Throws<ArgumentException>(() => OrderLine.Create(Product(2, CatalogRules.MaximumPrice), 2));
        Assert.Throws<ArgumentException>(() => Order.Create(1, 2, DateTimeOffset.UnixEpoch,
            [OrderLine.Create(Product(2, CatalogRules.MaximumPrice), 1), line]));
    }
}
