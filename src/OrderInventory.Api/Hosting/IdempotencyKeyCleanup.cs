using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Orders;

namespace OrderInventory.Api.Hosting;

/// <summary>Hourly removal of Idempotency-Key records older than the retention window.</summary>
public sealed class IdempotencyKeyCleanup(IServiceScopeFactory scopes, TimeProvider clock, ILogger<IdempotencyKeyCleanup> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var removed = await scope.ServiceProvider.GetRequiredService<IOrderData>()
                    .DeleteIdempotencyKeysAsync(clock.GetUtcNow() - OrderIdempotency.Retention, null, null, stoppingToken);
                if (removed > 0) logger.LogInformation("Removed {Count} expired idempotency keys", removed);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning("Idempotency key cleanup failed ({FailureType})", error.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
