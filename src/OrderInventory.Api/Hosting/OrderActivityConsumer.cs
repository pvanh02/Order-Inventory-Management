using OrderInventory.Application.Common;
using OrderInventory.Infrastructure.Coordination;
using StackExchange.Redis;

namespace OrderInventory.Api.Hosting;

/// <summary>
/// Reference consumer for the order stream: consumer group "order-activity", explicit XACK, pending-entry recovery
/// after a crash, and deduplication by outbox id because delivery is at least once. It records each event once as
/// a structured log line and a metric; real side effects (notifications, projections) would plug in here.
/// </summary>
public sealed class OrderActivityConsumer(IConnectionMultiplexer redis, CoordinationOptions options, ILogger<OrderActivityConsumer> logger) : BackgroundService
{
    private string Stream => OutboxPublisher.StreamName(options);
    public const string Group = "order-activity";
    private readonly string consumer = Environment.MachineName;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await EnsureGroupAsync();
                // "0" first re-reads entries delivered to this consumer but never acknowledged, then ">" reads new ones.
                foreach (var position in new[] { "0", ">" })
                {
                    var entries = await redis.GetDatabase().StreamReadGroupAsync(Stream, Group, consumer, position, count: 100);
                    foreach (var entry in entries) await HandleAsync(entry);
                }
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                logger.LogWarning("Order stream consumer failed ({FailureType}); retrying", error.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task EnsureGroupAsync()
    {
        try { await redis.GetDatabase().StreamCreateConsumerGroupAsync(Stream, Group, StreamPosition.Beginning, createStream: true); }
        catch (RedisServerException error) when (error.Message.StartsWith("BUSYGROUP", StringComparison.Ordinal)) { }
    }

    public async Task HandleAsync(StreamEntry entry)
    {
        var db = redis.GetDatabase();
        var id = (string?)entry["id"];
        // First delivery wins; a redelivered outbox id (publisher retry or consumer crash before XACK) is skipped.
        if (await db.StringSetAsync($"{options.KeyPrefix}events:seen:{Group}:{id}", "1", TimeSpan.FromDays(2), When.NotExists))
        {
            var type = (string?)entry["type"];
            AppMetrics.Order("event:" + type);
            logger.LogInformation("Order event {EventType} (outbox {OutboxId}) {Payload}", type, id, (string?)entry["payload"]);
        }
        await db.StreamAcknowledgeAsync(Stream, Group, entry.Id);
    }
}
