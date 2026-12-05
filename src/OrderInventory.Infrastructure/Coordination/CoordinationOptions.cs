namespace OrderInventory.Infrastructure.Coordination;

public sealed class CoordinationOptions
{
    /// <summary>Prefix for every Redis key, so tests and environments sharing one Redis do not collide.</summary>
    public string KeyPrefix { get; init; } = "oi:";
}
