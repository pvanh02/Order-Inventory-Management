namespace OrderInventory.Domain.Orders;

/// <summary>
/// Records which order a client-supplied Idempotency-Key produced, written in the same transaction as the order.
/// </summary>
public sealed class OrderIdempotencyKey
{
    public const int MaximumKeyLength = 64;
    private OrderIdempotencyKey() { }
    public int ActorId { get; private set; }
    public string Key { get; private set; } = string.Empty;
    public string RequestHash { get; private set; } = string.Empty;
    public int OrderId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static OrderIdempotencyKey Create(int actorId, string key, string requestHash, int orderId, DateTimeOffset createdAt)
    {
        if (actorId <= 0 || orderId <= 0) throw new ArgumentException("A positive actor and order are required.");
        if (string.IsNullOrEmpty(key) || key.Length > MaximumKeyLength) throw new ArgumentException("The idempotency key length is invalid.", nameof(key));
        if (requestHash.Length != 64) throw new ArgumentException("The request hash must be a SHA-256 hex string.", nameof(requestHash));
        return new() { ActorId = actorId, Key = key, RequestHash = requestHash, OrderId = orderId, CreatedAt = createdAt };
    }
}
