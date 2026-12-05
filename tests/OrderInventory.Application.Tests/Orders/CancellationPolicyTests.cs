using OrderInventory.Application.Common;
using OrderInventory.Application.Orders;
using OrderInventory.Application.Identity;
using OrderInventory.Domain.Identity;
using OrderInventory.Domain.Orders;
using OrderInventory.Domain.Inventory;

namespace OrderInventory.Application.Tests.Orders;

public sealed class CancellationPolicyTests
{
    [Theory]
    [InlineData(UserRole.Admin, 1, OrderStatus.Pending, true)]
    [InlineData(UserRole.Staff, 2, OrderStatus.Pending, true)]
    [InlineData(UserRole.Admin, 1, OrderStatus.Cancelled, false)]
    [InlineData(UserRole.Staff, 2, OrderStatus.Cancelled, false)]
    public void Authorized_cancel_or_repeat(UserRole role, int id, OrderStatus status, bool changes) =>
        Assert.Equal(changes, OrderLifecyclePolicy.ShouldCancel(new(id, role), new(1, 2, status)));

    [Theory]
    [InlineData(OrderStatus.Pending)]
    [InlineData(OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Completed)]
    public void Nonowner_cannot_cancel_or_repeat(OrderStatus status) =>
        Assert.Throws<ForbiddenException>(() => OrderLifecyclePolicy.ShouldCancel(new(3, UserRole.Staff), new(1, 2, status)));

    [Fact]
    public void Completed_is_terminal() => Assert.Equal("invalid_order_state",
        Assert.Throws<ConflictException>(() => OrderLifecyclePolicy.ShouldCancel(new(1, UserRole.Admin), new(1, 2, OrderStatus.Completed))).Code);

    [Theory]
    [InlineData(1, 7)]
    [InlineData(-1, 7)]
    [InlineData(1, 0)]
    public void Return_requires_positive_quantity_and_source(int delta, int source)
    {
        if(delta > 0 && source > 0)
            Assert.Equal(source, InventoryMovement.Create(1, delta, 1, MovementType.CancellationReturn, 1, null, DateTimeOffset.UnixEpoch, source).OrderLineId);
        else Assert.Throws<ArgumentException>(() => InventoryMovement.Create(1, delta, 1, MovementType.CancellationReturn, 1, null, DateTimeOffset.UnixEpoch, source));
    }
}
