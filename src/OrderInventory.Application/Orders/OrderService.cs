using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Domain.Inventory;
using OrderInventory.Domain.Orders;

namespace OrderInventory.Application.Orders;

public sealed class OrderService(IOrderData data, ICustomerData customers, ICatalogData catalog, IInventoryWriter writer, TimeProvider clock, IRequestLock? locks = null, IOutbox? outbox = null)
{
    public Task<PagedResult<OrderSummaryDto>> ListAsync(Actor actor, OrderListQuery query, CancellationToken cancellationToken)
    {
        Authorize(actor);
        return data.ListAsync(OrderQueryValidation.Normalize(query), cancellationToken);
    }

    public async Task<OrderDto> GetAsync(Actor actor, int id, CancellationToken cancellationToken)
    {
        Authorize(actor);
        return await data.ReadAsync(id, cancellationToken) ?? throw new NotFoundException("The order was not found.");
    }

    public async Task<OrderDto> CreateAsync(Actor actor, CreateOrderRequest request, CancellationToken cancellationToken) =>
        (await CreateAsync(actor, request, null, cancellationToken)).Order;

    /// <summary>
    /// Creates an order. With an Idempotency-Key, repeating the same request returns the original order
    /// (<c>Replayed</c> = true) instead of creating another one and deducting stock again.
    /// </summary>
    public async Task<(OrderDto Order, bool Replayed)> CreateAsync(Actor actor, CreateOrderRequest request, string? idempotencyKey, CancellationToken cancellationToken)
    {
        Authorize(actor);
        var normalized = OrderPricingPolicy.Normalize(request);
        var key = OrderIdempotency.NormalizeKey(idempotencyKey);
        if (key is null) return (await CreateOnceAsync(actor, request.CustomerId, normalized, null, cancellationToken), false);

        var hash = OrderIdempotency.Hash(request.CustomerId, normalized);
        if (await ReplayAsync(actor, key, hash, cancellationToken) is { } earlier) { AppMetrics.Order("replayed"); return (earlier, true); }
        // Redis only rejects a parallel duplicate early; the SQL key row below is what guarantees one order.
        var lockKey = $"idem:{actor.UserId}:{key}";
        if (locks is not null && !await locks.TryAcquireAsync(lockKey, OrderIdempotency.InFlightLock, cancellationToken))
            throw new ConflictException("idempotency_key_in_progress", "A request with this Idempotency-Key is still being processed.");
        try
        {
            if (await ReplayAsync(actor, key, hash, cancellationToken) is { } raced) { AppMetrics.Order("replayed"); return (raced, true); }
            return (await CreateOnceAsync(actor, request.CustomerId, normalized, (key, hash), cancellationToken), false);
        }
        catch (ConflictException error) when (error.Code == "duplicate_idempotency_key")
        {
            // A concurrent request with the same key committed first (possible when Redis was unavailable).
            var winner = await ReplayAsync(actor, key, hash, cancellationToken);
            if (winner is null) throw;
            AppMetrics.Order("replayed");
            return (winner, true);
        }
        finally
        {
            if (locks is not null) await locks.ReleaseAsync(lockKey, CancellationToken.None);
        }
    }

    private async Task<OrderDto?> ReplayAsync(Actor actor, string key, string hash, CancellationToken cancellationToken)
    {
        var record = await data.FindIdempotencyKeyAsync(actor.UserId, key, cancellationToken);
        if (record is null || record.CreatedAt <= clock.GetUtcNow() - OrderIdempotency.Retention) return null;
        if (record.RequestHash != hash)
            throw new UnprocessableException("idempotency_key_mismatch", "This Idempotency-Key was already used for a different order request.");
        return await data.ReadAsync(record.OrderId, cancellationToken) ?? throw new InvalidOperationException("The idempotent order is missing.");
    }

    private async Task<OrderDto> CreateOnceAsync(Actor actor, int customerId, IReadOnlyList<OrderLineRequest> normalized,
        (string Key, string Hash)? idempotency, CancellationToken cancellationToken)
    {
        await using var transaction = await data.BeginTransactionAsync(cancellationToken);
        if (idempotency is { } expiredKey) // an expired record for the same key must not block reuse
            await data.DeleteIdempotencyKeysAsync(clock.GetUtcNow() - OrderIdempotency.Retention, actor.UserId, expiredKey.Key, cancellationToken);
        var result = await CreateCoreAsync(actor, customerId, normalized, cancellationToken);
        if (idempotency is { } record)
            data.Add(OrderIdempotencyKey.Create(actor.UserId, record.Key, record.Hash, result.Id, clock.GetUtcNow()));
        outbox?.Enqueue(OrderEventTypes.Created, Event(result), result.CreatedAt);
        if (idempotency is not null || outbox is not null) await data.SaveChangesAsync(cancellationToken);
        try { await transaction.CommitAsync(cancellationToken); }
        catch (ConflictException) { throw; }
        catch (Exception) { throw new CommitOutcomeUnknownException(result.Id); }
        AppMetrics.Order("created");
        return result;
    }

    public async Task<OrderDto> CompleteAsync(Actor actor, int id, CancellationToken cancellationToken)
    {
        Authorize(actor);
        await using var transaction = await data.BeginTransactionAsync(cancellationToken);
        var state = await data.LockLifecycleAsync(id, cancellationToken) ?? throw new NotFoundException("The order was not found.");
        if (!OrderLifecyclePolicy.ShouldComplete(actor, state))
            return await data.ReadAsync(id, cancellationToken) ?? throw new InvalidOperationException("The locked order is missing.");
        if (!await data.TryCompleteAsync(id, actor.UserId, clock.GetUtcNow(), cancellationToken))
            throw new ConflictException("invalid_order_state", "The order state changed before completion.");
        var result = await data.ReadAsync(id, cancellationToken) ?? throw new InvalidOperationException("The completed order is missing.");
        if (outbox is not null)
        {
            outbox.Enqueue(OrderEventTypes.Completed, Event(result), result.CompletedAt ?? clock.GetUtcNow());
            await data.SaveChangesAsync(cancellationToken);
        }
        try { await transaction.CommitAsync(cancellationToken); }
        catch (ConflictException) { throw; }
        catch (Exception) { throw new CommitOutcomeUnknownException(id); }
        AppMetrics.Order("completed");
        return result;
    }

    public async Task<OrderDto> CancelAsync(Actor actor, int id, CancelOrderRequest request, CancellationToken cancellationToken)
    {
        Authorize(actor);
        var reason = request.Reason?.Trim();
        if (reason?.Length > 512) throw OrderPricingPolicy.Invalid("reason", "Reason must not exceed 512 characters.");
        if (string.IsNullOrEmpty(reason)) reason = null;
        await using var transaction = await data.BeginTransactionAsync(cancellationToken);
        var state = await data.LockLifecycleAsync(id, cancellationToken) ?? throw new NotFoundException("The order was not found.");
        if (!OrderLifecyclePolicy.ShouldCancel(actor, state))
            return await data.ReadAsync(id, cancellationToken) ?? throw new InvalidOperationException("The locked order is missing.");
        var now = clock.GetUtcNow();
        if (!await data.TryCancelAsync(id, actor.UserId, now, reason, cancellationToken))
            throw new ConflictException("invalid_order_state", "The order state changed before cancellation.");
        var order = await data.ReadAsync(id, cancellationToken) ?? throw new InvalidOperationException("The cancelled order is missing.");
        foreach (var line in order.Lines.OrderBy(line => line.ProductId))
            await writer.ApplyAsync(new(line.ProductId, line.Quantity, MovementType.CancellationReturn, actor.UserId, reason, now, line.Id), cancellationToken);
        outbox?.Enqueue(OrderEventTypes.Cancelled, Event(order) with { Status = "Cancelled" }, now);
        await data.SaveChangesAsync(cancellationToken);
        try { await transaction.CommitAsync(cancellationToken); }
        catch (ConflictException) { throw; }
        catch (Exception) { throw new CommitOutcomeUnknownException(id); }
        AppMetrics.Order("cancelled");
        return order;
    }

    // Seed owner supplies the active transaction; adapters reject lock/write calls without one.
    internal Task<OrderDto> CreateWithinTransactionAsync(Actor actor, CreateOrderRequest request, CancellationToken cancellationToken)
    {
        Authorize(actor);
        return CreateCoreAsync(actor, request.CustomerId, OrderPricingPolicy.Normalize(request), cancellationToken);
    }

    private async Task<OrderDto> CreateCoreAsync(Actor actor, int customerId, IReadOnlyList<OrderLineRequest> normalized, CancellationToken cancellationToken)
    {
        var customer = await customers.FindAsync(customerId, true, cancellationToken);
        if (customer is null || customer.IsDeleted) throw new NotFoundException("The customer was not found.");
        List<OrderLine> lines = [];
        foreach (var line in normalized)
        {
            var product = await catalog.FindProductAsync(line.ProductId, true, cancellationToken);
            if (product is null || product.IsDeleted) throw new NotFoundException("The product was not found.");
            try { lines.Add(OrderLine.Create(product, line.Quantity)); }
            catch (ArgumentException) { throw OrderPricingPolicy.Invalid("lines", "The line amount exceeds the supported whole VND range."); }
        }
        Order order;
        try { order = Order.Create(customer.Id, actor.UserId, clock.GetUtcNow(), lines); }
        catch (ArgumentException) { throw OrderPricingPolicy.Invalid("lines", "The order total exceeds the supported whole VND range."); }
        data.Add(order);
        await data.SaveChangesAsync(cancellationToken);
        foreach (var line in order.Lines.OrderBy(line => line.ProductId))
            await writer.ApplyAsync(new(line.ProductId, -line.Quantity, MovementType.Sale, actor.UserId, null, order.CreatedAt, line.Id), cancellationToken);
        await data.SaveChangesAsync(cancellationToken);
        var result = await data.ReadAsync(order.Id, cancellationToken) ?? throw new InvalidOperationException("The saved order is missing.");
        return result;
    }

    private static OrderEvent Event(OrderDto order) => new(order.Id, order.CustomerId, order.CreatedBy, order.Total, order.Status);

    private static void Authorize(Actor actor)
    {
        if (actor.UserId <= 0 || !Enum.IsDefined(actor.Role)) throw new ForbiddenException();
    }
}
