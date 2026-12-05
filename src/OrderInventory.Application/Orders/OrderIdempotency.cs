using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using OrderInventory.Domain.Orders;

namespace OrderInventory.Application.Orders;

/// <summary>Idempotency-Key rules for order creation (optional header, 24-hour retention).</summary>
public static partial class OrderIdempotency
{
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);
    public static readonly TimeSpan InFlightLock = TimeSpan.FromSeconds(30);

    [GeneratedRegex("^[A-Za-z0-9_-]+$")]
    private static partial Regex KeyFormat();

    /// <returns>The trimmed key, or null when the client sent none.</returns>
    public static string? NormalizeKey(string? key)
    {
        if (key is null) return null;
        var value = key.Trim();
        if (value.Length is 0 or > OrderIdempotencyKey.MaximumKeyLength || !KeyFormat().IsMatch(value))
            throw OrderPricingPolicy.Invalid("Idempotency-Key", "Use 1 to 64 letters, digits, '-' or '_' (a UUID works).");
        return value;
    }

    /// <summary>Hash of the normalized request, so equivalent bodies (reordered or split duplicate lines) match.</summary>
    public static string Hash(int customerId, IReadOnlyList<OrderLineRequest> normalizedLines)
    {
        var text = customerId + "|" + string.Join(";", normalizedLines.Select(line => $"{line.ProductId}x{line.Quantity}"));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
