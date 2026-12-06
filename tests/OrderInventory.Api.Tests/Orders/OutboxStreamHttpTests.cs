using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OrderInventory.Api.Hosting;
using OrderInventory.Api.Tests.Identity;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Customers;
using OrderInventory.Application.Inventory;
using OrderInventory.Application.Orders;
using OrderInventory.Infrastructure.Coordination;
using StackExchange.Redis;

namespace OrderInventory.Api.Tests.Orders;

/// <summary>Outbox rows commit with the order change and reach a Redis stream; needs the Compose Redis (or ConnectionStrings:Redis).</summary>
public sealed class OutboxStreamHttpTests : ApiTestBase
{
    private readonly string prefix = $"test:{Guid.NewGuid():N}:";

    protected override IReadOnlyDictionary<string, string> Settings => new Dictionary<string, string>
    {
        ["ConnectionStrings:Redis"] = new ConfigurationBuilder().AddUserSecrets("order-inventory-local").AddEnvironmentVariables().Build()
            .GetConnectionString("Redis") ?? "127.0.0.1:16379",
        ["Redis:KeyPrefix"] = prefix,
    };

    [Fact]
    public async Task Order_changes_reach_the_stream_once_and_a_rolled_back_order_emits_nothing()
    {
        var (customer, product) = await SetupAsync();
        using var shortage = await Client.PostAsJsonAsync("/api/v1/orders", new CreateOrderRequest(customer, [new(product, 99)]));
        Assert.Equal(HttpStatusCode.Conflict, shortage.StatusCode);
        using var created = await Client.PostAsJsonAsync("/api/v1/orders", new CreateOrderRequest(customer, [new(product, 1)]));
        var order = (await created.Content.ReadFromJsonAsync<OrderDto>())!;
        using var completed = await Client.PostAsync($"/api/v1/orders/{order.Id}/complete", null);
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);

        await using (var verify = Sql.CreateContext())
            Assert.Equal(["OrderCreated", "OrderCompleted"], await verify.OutboxMessages.OrderBy(item => item.Id).Select(item => item.Type).ToListAsync());

        var redis = Services.GetRequiredService<IConnectionMultiplexer>();
        var stream = OutboxPublisher.StreamName(Services.GetRequiredService<CoordinationOptions>());
        StreamEntry[] entries = [];
        for (var i = 0; i < 50 && entries.Length < 2; i++) { await Task.Delay(200); entries = await redis.GetDatabase().StreamRangeAsync(stream); }
        Assert.Equal(["OrderCreated", "OrderCompleted"], entries.Select(entry => (string)entry["type"]!));

        // The publisher appends to the stream before committing PublishedAt, so wait for the SQL side too.
        var unpublished = -1;
        for (var i = 0; i < 50 && unpublished != 0; i++)
        {
            if (i > 0) await Task.Delay(200);
            await using var verify = Sql.CreateContext();
            unpublished = await verify.OutboxMessages.CountAsync(item => item.PublishedAt == null);
        }
        Assert.Equal(0, unpublished);

        // The background consumer acknowledges everything; a redelivery of the same outbox id is skipped by dedup.
        var consumer = Services.GetServices<IHostedService>().OfType<OrderActivityConsumer>().Single();
        // Zero pending also holds before the consumer reads anything, so first wait until both events were handled.
        var seen = entries.Select(entry => (RedisKey)$"{prefix}events:seen:{OrderActivityConsumer.Group}:{(string)entry["id"]!}").ToArray();
        for (var i = 0; i < 50 && await redis.GetDatabase().KeyExistsAsync(seen) < seen.Length; i++) await Task.Delay(200);
        Assert.Equal(seen.Length, await redis.GetDatabase().KeyExistsAsync(seen));
        for (var i = 0; i < 50 && (await redis.GetDatabase().StreamPendingAsync(stream, OrderActivityConsumer.Group)).PendingMessageCount > 0; i++) await Task.Delay(200);
        Assert.Equal(0, (await redis.GetDatabase().StreamPendingAsync(stream, OrderActivityConsumer.Group)).PendingMessageCount);
        await consumer.HandleAsync(entries[0]);

        var server = redis.GetServers()[0];
        await foreach (var key in server.KeysAsync(pattern: prefix + "*")) await redis.GetDatabase().KeyDeleteAsync(key);
    }

    private async Task<(int Customer, int Product)> SetupAsync()
    {
        Authorize(await LoginAsync());
        using var c = await Client.PostAsJsonAsync("/api/v1/customers", new CustomerRequest("Customer"));
        var customer = (await c.Content.ReadFromJsonAsync<CustomerDto>())!.Id;
        using var category = await Client.PostAsJsonAsync("/api/v1/categories", new CategoryRequest("Outbox"));
        var categoryId = (await category.Content.ReadFromJsonAsync<CategoryDto>())!.Id;
        using var p = await Client.PostAsJsonAsync("/api/v1/products", new CreateProductRequest(categoryId, "OUTBOX-TEST", "Product", 25));
        var product = (await p.Content.ReadFromJsonAsync<ProductDto>())!.Id;
        using var stock = await Client.PostAsJsonAsync("/api/v1/inventory/receipts", new ReceiptRequest(product, 2));
        Assert.Equal(HttpStatusCode.OK, stock.StatusCode);
        return (customer, product);
    }
}
