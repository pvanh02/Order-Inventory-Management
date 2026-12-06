using System.Text.Json;
using OrderInventory.Application.Abstractions;
using OrderInventory.Domain.Orders;

namespace OrderInventory.Infrastructure.Persistence;

/// <summary>Adds outbox rows to the scoped DbContext; the owner's SaveChanges/commit persists them atomically.</summary>
public sealed class EfOutbox(OrderInventoryDbContext context) : IOutbox
{
    public void Enqueue<T>(string type, T payload, DateTimeOffset occurredAt)
    {
        if (context.Database.CurrentTransaction is null) throw new InvalidOperationException("Outbox messages require the owner's transaction.");
        context.OutboxMessages.Add(OutboxMessage.Create(type, JsonSerializer.Serialize(payload, JsonSerializerOptions.Web), occurredAt));
    }
}
