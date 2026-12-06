namespace OrderInventory.Application.Abstractions;

/// <summary>Records a business event inside the caller's open transaction; it commits or rolls back with it.</summary>
public interface IOutbox
{
    void Enqueue<T>(string type, T payload, DateTimeOffset occurredAt);
}
