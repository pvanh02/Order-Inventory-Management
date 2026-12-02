using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Orders;
using OrderInventory.Domain.Catalog;
using OrderInventory.Domain.Customers;
using OrderInventory.Domain.Inventory;

namespace OrderInventory.Application.Seeding;

// Fixed, independently specified oracle: local Jan31=70, Feb1=150, Feb2=0; total220.
public sealed class RevenueSeedService(IOrderData data, ICatalogData catalog, ICustomerData customers, IInventoryWriter writer,
    ISeedHistoryStore history, IUserStore users)
{
    public async Task SeedAsync(CancellationToken ct = default)
    {
        await using var transaction = await data.BeginTransactionAsync(ct);
        if (await history.ExistsAsync("v1", "revenue-demo", ct)) return;
        if (await catalog.SkuExistsAsync("REPORT-A", ct) || await catalog.SkuExistsAsync("REPORT-B", ct))
            throw new InvalidOperationException("Report demo SKUs are already reserved; no report seed applied.");
        var admin = (await users.ListAsync(new() { Role = "Admin", IsActive = true, PageSize = 1 }, ct)).Single();
        var actor = new Actor(admin.Id, admin.Role);
        var start = new DateTimeOffset(2026, 1, 30, 0, 0, 0, TimeSpan.Zero);
        var category = Category.Create("Revenue demonstration", null, start); catalog.Add(category); await data.SaveChangesAsync(ct);
        var a = Product.Create(category.Id, "REPORT-A", "Report A original", 10, null, start);
        var b = Product.Create(category.Id, "REPORT-B", "Report B", 25, null, start);
        catalog.Add(a); catalog.Add(b); await data.SaveChangesAsync(ct);
        catalog.Add(InventoryBalance.Create(a.Id)); catalog.Add(InventoryBalance.Create(b.Id)); await data.SaveChangesAsync(ct);
        await writer.ApplyAsync(new(a.Id, 20, MovementType.Receipt, admin.Id, null, start), ct);
        await writer.ApplyAsync(new(b.Id, 20, MovementType.Receipt, admin.Id, null, start), ct);
        var customer = Customer.Create("Revenue demo customer", null, null, null, start); customers.Add(customer); await data.SaveChangesAsync(ct);
        customers.Add(CustomerAuditEntry.Create(customer.Id, admin.Id, CustomerAuditAction.Created, ["name"], start)); await data.SaveChangesAsync(ct);
        async Task<OrderDto> Create(DateTimeOffset at, params OrderLineRequest[] lines)
        {
            var service = new OrderService(data, customers, catalog, writer, new Clock(at.AddHours(-1)));
            return await service.CreateWithinTransactionAsync(actor, new(customer.Id, lines), ct);
        }
        async Task Complete(DateTimeOffset at, params OrderLineRequest[] lines)
        { var order = await Create(at, lines); if (!await data.TryCompleteAsync(order.Id, admin.Id, at, ct)) throw new InvalidOperationException("Report seed transition failed."); }
        // Jan31 23:59:59 local: A2*10+B2*25=70; next local day: renamed A5*20+B2*25=150.
        await Complete(new(2026,1,31,16,59,59,TimeSpan.Zero), new OrderLineRequest(a.Id,2),new OrderLineRequest(b.Id,2));
        a.Update(category.Id, "Report A latest", 20, null); await data.SaveChangesAsync(ct);
        await Complete(new(2026,1,31,17,0,0,TimeSpan.Zero),new OrderLineRequest(a.Id,5),new OrderLineRequest(b.Id,2));
        await Create(new(2026,2,1,0,0,0,TimeSpan.Zero),new OrderLineRequest(a.Id,1)); // Pending excluded.
        var cancelled = await Create(new(2026,2,1,1,0,0,TimeSpan.Zero),new OrderLineRequest(b.Id,1));
        if (!await data.TryCancelAsync(cancelled.Id,admin.Id,new(2026,2,1,1,0,0,TimeSpan.Zero),"Demo",ct)) throw new InvalidOperationException("Report seed transition failed.");
        foreach(var line in cancelled.Lines) await writer.ApplyAsync(new(line.ProductId,line.Quantity,MovementType.CancellationReturn,admin.Id,"Demo",new(2026,2,1,1,0,0,TimeSpan.Zero),line.Id),ct);
        history.Add("v1","revenue-demo",start); await data.SaveChangesAsync(ct); await transaction.CommitAsync(ct);
    }
    private sealed class Clock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
}
