using OrderInventory.Application.Common;
using OrderInventory.Application.Orders;

namespace OrderInventory.Application.Tests.Orders;

public sealed class OrderQueryTests
{
    [Theory]
    [InlineData("page")]
    [InlineData("size")]
    [InlineData("sort")]
    [InlineData("customer")]
    [InlineData("actor")]
    [InlineData("product")]
    [InlineData("status")]
    [InlineData("search")]
    [InlineData("time")]
    [InlineData("fraction")]
    [InlineData("range")]
    [InlineData("negative")]
    public void Invalid_query_is_rejected_with_validation(string invalid)
    {
        var query = invalid switch
        {
            "page" => new OrderListQuery { Page = 0 }, "size" => new() { PageSize = 101 },
            "sort" => new() { Sort = "total; DROP TABLE Orders" }, "customer" => new() { CustomerId = 0 },
            "actor" => new() { CreatedBy = -1 }, "product" => new() { ProductId = 0 },
            "status" => new() { Status = "Shipped" }, "search" => new() { Search = new string('x', 201) },
            "time" => new() { From = DateTimeOffset.UnixEpoch, To = DateTimeOffset.UnixEpoch },
            "fraction" => new() { MinTotal = 0.5m }, "range" => new() { MinTotal = 20, MaxTotal = 10 },
            _ => new() { MaxTotal = -1 }
        };
        Assert.Throws<ValidationException>(() => OrderQueryValidation.Normalize(query));
    }
    [Fact]
    public void Query_normalizes_utc_status_and_search_without_changing_instant()
    {
        var start = new DateTimeOffset(2026, 1, 1, 7, 0, 0, TimeSpan.FromHours(7));
        var query = OrderQueryValidation.Normalize(new() { From = start, To = start.AddDays(1), Status = " pending ", Search = " SKU ", MinTotal = 0, MaxTotal = 999999999999999999m });
        Assert.Equal("Pending", query.Status);
        Assert.Equal("SKU", query.Search);
        Assert.Equal(TimeSpan.Zero, query.From!.Value.Offset);
        Assert.Equal(start.UtcDateTime, query.From.Value.UtcDateTime);
        Assert.Null(OrderQueryValidation.Normalize(new() { Search = " " }).Search);
    }
}
