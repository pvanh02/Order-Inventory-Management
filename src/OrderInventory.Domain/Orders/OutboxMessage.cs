namespace OrderInventory.Domain.Orders;

/// <summary>
/// Business event stored in the same transaction as the change it describes, then published asynchronously.
/// Delivery is at least once; consumers deduplicate by <see cref="Id"/>.
/// </summary>
public sealed class OutboxMessage
{
    private OutboxMessage() { }
    public long Id { get; private set; }
    public string Type { get; private set; } = string.Empty;
    public string Payload { get; private set; } = string.Empty;
    public DateTimeOffset OccurredAt { get; private set; }
    public DateTimeOffset? PublishedAt { get; private set; }

    public static OutboxMessage Create(string type, string payload, DateTimeOffset occurredAt)
    {
        if (string.IsNullOrWhiteSpace(type) || type.Length > 100) throw new ArgumentException("A short event type is required.", nameof(type));
        if (string.IsNullOrWhiteSpace(payload)) throw new ArgumentException("A payload is required.", nameof(payload));
        return new() { Type = type, Payload = payload, OccurredAt = occurredAt };
    }
}
