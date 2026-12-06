using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OrderInventory.Domain.Catalog;
using OrderInventory.Domain.Customers;
using OrderInventory.Domain.Identity;
using OrderInventory.Domain.Orders;

namespace OrderInventory.Infrastructure.Persistence.Configurations;

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> entity)
    {
        entity.ToTable("Orders", table =>
        {
            table.HasCheckConstraint("CK_Orders_Total", "[Total] > 0");
            table.HasCheckConstraint("CK_Orders_State", "([Status] = 1 AND [CompletedAt] IS NULL AND [CompletedBy] IS NULL AND [CancelledAt] IS NULL AND [CancelledBy] IS NULL AND [CancellationReason] IS NULL) OR ([Status] = 2 AND [CompletedAt] IS NOT NULL AND [CompletedBy] IS NOT NULL AND [CancelledAt] IS NULL AND [CancelledBy] IS NULL AND [CancellationReason] IS NULL) OR ([Status] = 3 AND [CancelledAt] IS NOT NULL AND [CancelledBy] IS NOT NULL AND [CompletedAt] IS NULL AND [CompletedBy] IS NULL)");
        });
        entity.HasKey(item => item.Id);
        entity.Property(item => item.Total).HasPrecision(18, 0);
        entity.Property(item => item.RowVersion).IsRowVersion();
        entity.Property(item => item.CancellationReason).HasMaxLength(512);
        entity.HasOne<Customer>().WithMany().HasForeignKey(item => item.CustomerId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<UserAccount>().WithMany().HasForeignKey(item => item.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<UserAccount>().WithMany().HasForeignKey(item => item.CompletedBy).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<UserAccount>().WithMany().HasForeignKey(item => item.CancelledBy).OnDelete(DeleteBehavior.Restrict);
        entity.HasMany(item => item.Lines).WithOne().HasForeignKey(line => line.OrderId).OnDelete(DeleteBehavior.Restrict);
        entity.Navigation(item => item.Lines).HasField("lines").UsePropertyAccessMode(PropertyAccessMode.Field);
        entity.HasIndex(item => new { item.CreatedAt, item.Id });
        entity.HasIndex(item => item.CompletedAt).HasFilter("[Status] = 2 AND [CompletedAt] IS NOT NULL")
            .IncludeProperties(item => item.Total);
    }
}

internal sealed class OrderLineConfiguration : IEntityTypeConfiguration<OrderLine>
{
    public void Configure(EntityTypeBuilder<OrderLine> entity)
    {
        entity.ToTable("OrderLines", table =>
        {
            table.HasCheckConstraint("CK_OrderLines_Quantity", "[Quantity] > 0");
            table.HasCheckConstraint("CK_OrderLines_Amounts", "[UnitPriceSnapshot] > 0 AND [LineTotal] > 0 AND CONVERT(decimal(38,0), [LineTotal]) = CONVERT(decimal(38,0), [UnitPriceSnapshot]) * [Quantity]");
        });
        entity.HasKey(item => item.Id);
        entity.HasAlternateKey(item => new { item.Id, item.ProductId });
        entity.HasIndex(item => new { item.OrderId, item.ProductId }).IsUnique();
        entity.Property(item => item.SkuSnapshot).HasMaxLength(64).IsRequired();
        entity.Property(item => item.NameSnapshot).HasMaxLength(200).IsRequired();
        entity.Property(item => item.UnitPriceSnapshot).HasPrecision(18, 0);
        entity.Property(item => item.LineTotal).HasPrecision(18, 0);
        entity.HasOne<Product>().WithMany().HasForeignKey(item => item.ProductId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class OrderIdempotencyKeyConfiguration : IEntityTypeConfiguration<OrderIdempotencyKey>
{
    public void Configure(EntityTypeBuilder<OrderIdempotencyKey> entity)
    {
        entity.ToTable("OrderIdempotencyKeys");
        entity.HasKey(item => new { item.ActorId, item.Key }).HasName("PK_OrderIdempotencyKeys");
        entity.Property(item => item.Key).HasMaxLength(OrderIdempotencyKey.MaximumKeyLength).IsUnicode(false);
        entity.Property(item => item.RequestHash).HasMaxLength(64).IsFixedLength().IsUnicode(false);
        entity.HasIndex(item => item.CreatedAt);
        entity.HasOne<UserAccount>().WithMany().HasForeignKey(item => item.ActorId).OnDelete(DeleteBehavior.Restrict);
        entity.HasOne<Order>().WithMany().HasForeignKey(item => item.OrderId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> entity)
    {
        entity.ToTable("OutboxMessages");
        entity.HasKey(item => item.Id);
        entity.Property(item => item.Type).HasMaxLength(100).IsUnicode(false);
        // Publisher scans unpublished rows in id order.
        entity.HasIndex(item => item.Id).HasFilter("[PublishedAt] IS NULL").HasDatabaseName("IX_OutboxMessages_Unpublished");
    }
}
