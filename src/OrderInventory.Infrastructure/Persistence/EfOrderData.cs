using System.Data;
using Microsoft.EntityFrameworkCore;
using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Orders;
using OrderInventory.Domain.Orders;
using OrderInventory.Application.Common;

namespace OrderInventory.Infrastructure.Persistence;

public sealed class EfOrderData(OrderInventoryDbContext context) : IOrderData
{
    public async Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken) =>
        new EfUnitOfWorkTransaction(await PersistenceErrors.ExecuteAsync(() => context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)));
    public void Add(Order order)
    {
        RequireTransaction();
        context.Orders.Add(order);
    }
    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        RequireTransaction();
        await PersistenceErrors.ExecuteAsync(() => context.SaveChangesAsync(cancellationToken),
            "PK_OrderIdempotencyKeys", "duplicate_idempotency_key", "The idempotency key was used by a concurrent request.");
    }
    public Task<OrderIdempotencyKey?> FindIdempotencyKeyAsync(int actorId, string key, CancellationToken cancellationToken) =>
        PersistenceErrors.ExecuteAsync(() => context.OrderIdempotencyKeys.AsNoTracking()
            .SingleOrDefaultAsync(item => item.ActorId == actorId && item.Key == key, cancellationToken));
    public void Add(OrderIdempotencyKey key)
    {
        RequireTransaction();
        context.OrderIdempotencyKeys.Add(key);
    }
    public Task<int> DeleteIdempotencyKeysAsync(DateTimeOffset createdBefore, int? actorId, string? key, CancellationToken cancellationToken) =>
        PersistenceErrors.ExecuteAsync(() => context.OrderIdempotencyKeys
            .Where(item => item.CreatedAt < createdBefore && (actorId == null || item.ActorId == actorId) && (key == null || item.Key == key))
            .ExecuteDeleteAsync(cancellationToken));
    public async Task<OrderDto?> ReadAsync(int id, CancellationToken cancellationToken)
    {
        var order = await context.Orders.AsNoTracking().Include(item => item.Lines).SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        return order is null ? null : new(order.Id, order.CustomerId, order.CreatedBy, order.CreatedAt, order.Status.ToString(), order.Total,
            order.CompletedAt, order.CancelledAt, order.Lines.OrderBy(line => line.ProductId).Select(line => new OrderLineDto(line.Id, line.ProductId,
                line.Quantity, line.SkuSnapshot, line.NameSnapshot, line.UnitPriceSnapshot, line.LineTotal)).ToArray())
            { CompletedBy = order.CompletedBy, CancelledBy = order.CancelledBy, CancellationReason = order.CancellationReason };
    }
    public async Task<OrderLifecycleState?> LockLifecycleAsync(int id, CancellationToken cancellationToken)
    {
        RequireTransaction();
        return await PersistenceErrors.ExecuteAsync(() => context.Orders
            .FromSqlInterpolated($"SELECT * FROM [Orders] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {id}")
            .AsNoTracking().Select(item => new OrderLifecycleState(item.Id, item.CreatedBy, item.Status))
            .SingleOrDefaultAsync(cancellationToken));
    }
    public async Task<bool> TryCompleteAsync(int id, int actorId, DateTimeOffset completedAt, CancellationToken cancellationToken)
    {
        RequireTransaction();
        var affected = await PersistenceErrors.ExecuteAsync(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [Orders] SET [Status] = 2, [CompletedAt] = {completedAt}, [CompletedBy] = {actorId} WHERE [Id] = {id} AND [Status] = 1", cancellationToken));
        return affected == 1;
    }
    public async Task<bool> TryCancelAsync(int id, int actorId, DateTimeOffset cancelledAt, string? reason, CancellationToken cancellationToken)
    {
        RequireTransaction();
        var affected = await PersistenceErrors.ExecuteAsync(() => context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE [Orders] SET [Status] = 3, [CancelledAt] = {cancelledAt}, [CancelledBy] = {actorId}, [CancellationReason] = {reason} WHERE [Id] = {id} AND [Status] = 1", cancellationToken));
        return affected == 1;
    }
    public async Task<PagedResult<OrderSummaryDto>> ListAsync(OrderListQuery query, CancellationToken cancellationToken)
    {
        var rows = context.Orders.AsNoTracking().AsQueryable();
        if (query.CustomerId.HasValue) rows = rows.Where(item => item.CustomerId == query.CustomerId);
        if (query.CreatedBy.HasValue) rows = rows.Where(item => item.CreatedBy == query.CreatedBy);
        if (query.ProductId.HasValue) rows = rows.Where(item => item.Lines.Any(line => line.ProductId == query.ProductId));
        if (query.Status is not null)
        {
            var status = Enum.Parse<OrderStatus>(query.Status);
            rows = rows.Where(item => item.Status == status);
        }
        if (query.Search is not null) rows = rows.Where(item => item.Lines.Any(line => line.SkuSnapshot.Contains(query.Search) || line.NameSnapshot.Contains(query.Search)));
        if (query.From.HasValue) rows = rows.Where(item => item.CreatedAt >= query.From);
        if (query.To.HasValue) rows = rows.Where(item => item.CreatedAt < query.To);
        if (query.MinTotal.HasValue) rows = rows.Where(item => item.Total >= query.MinTotal);
        if (query.MaxTotal.HasValue) rows = rows.Where(item => item.Total <= query.MaxTotal);
        var count = await rows.CountAsync(cancellationToken);
        var ordered = query.Sort switch
        {
            "id" => rows.OrderBy(item => item.Id),
            "-id" => rows.OrderByDescending(item => item.Id),
            "createdAt" => rows.OrderBy(item => item.CreatedAt).ThenBy(item => item.Id),
            "total" => rows.OrderBy(item => item.Total).ThenBy(item => item.Id),
            "-total" => rows.OrderByDescending(item => item.Total).ThenBy(item => item.Id),
            _ => rows.OrderByDescending(item => item.CreatedAt).ThenBy(item => item.Id)
        };
        var offset = ((long)query.Page - 1) * query.PageSize;
        var items = offset > int.MaxValue ? [] : await ordered.Skip((int)offset).Take(query.PageSize)
            .Select(item => new OrderSummaryDto(item.Id, item.CustomerId, item.CreatedBy, item.CreatedAt, item.Status.ToString(), item.Total, item.Lines.Count))
            .ToListAsync(cancellationToken);
        return new(items, query.Page, query.PageSize, count);
    }
    private void RequireTransaction()
    {
        if (context.Database.CurrentTransaction is null) throw new InvalidOperationException("Order writes require the owner's transaction.");
    }
}
