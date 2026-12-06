namespace OrderInventory.Application.Orders;

public sealed record OrderEvent(int OrderId, int CustomerId, int ActorId, decimal Total, string Status);

public static class OrderEventTypes
{
    public const string Created = "OrderCreated";
    public const string Completed = "OrderCompleted";
    public const string Cancelled = "OrderCancelled";
}
