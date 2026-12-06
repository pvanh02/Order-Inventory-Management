using Microsoft.EntityFrameworkCore;
using OrderInventory.Infrastructure.Persistence;
using OrderInventory.Infrastructure.Coordination;
using StackExchange.Redis;

namespace OrderInventory.Api.Hosting;

/// <summary>
/// Moves committed outbox rows to the Redis stream "{KeyPrefix}orders". A row is marked published only after XADD
/// succeeds, so a crash in between re-sends it (at least once); consumers deduplicate by outbox id.
/// UPDLOCK + READPAST lets several API instances publish without sending the same row concurrently.
/// </summary>
public sealed class OutboxPublisher(IServiceScopeFactory scopes, IConnectionMultiplexer redis, CoordinationOptions options, TimeProvider clock, ILogger<OutboxPublisher> logger) : BackgroundService
{
    public static string StreamName(CoordinationOptions options) => options.KeyPrefix + "orders";
    private const int BatchSize = 100;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { while (await PublishBatchAsync(stoppingToken) == BatchSize) { } }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning("Outbox publish failed ({FailureType}); will retry", error.GetType().Name);
            }
        }
    }

    public async Task<int> PublishBatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<OrderInventoryDbContext>();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var batch = await context.OutboxMessages
            .FromSqlInterpolated($"SELECT TOP ({BatchSize}) * FROM [OutboxMessages] WITH (UPDLOCK, READPAST, ROWLOCK) WHERE [PublishedAt] IS NULL ORDER BY [Id]")
            .AsNoTracking().ToListAsync(cancellationToken);
        if (batch.Count == 0) return 0;
        var db = redis.GetDatabase();
        foreach (var message in batch)
            await db.StreamAddAsync(StreamName(options), [new("id", message.Id), new("type", message.Type), new("payload", message.Payload),
                new("occurredAt", message.OccurredAt.ToString("O"))], maxLength: 100_000, useApproximateMaxLength: true);
        var ids = batch.Select(item => item.Id).ToArray();
        var now = clock.GetUtcNow();
        await context.OutboxMessages.Where(item => ids.Contains(item.Id))
            .ExecuteUpdateAsync(set => set.SetProperty(item => item.PublishedAt, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return batch.Count;
    }
}
