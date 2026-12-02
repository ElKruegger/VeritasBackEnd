using LuxuryStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxuryStore.Infrastructure.Persistence.Configurations;

public class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("Orders", table =>
        {
            table.HasCheckConstraint("CK_Orders_Amounts",
                "\"Subtotal\" >= 0 AND \"ShippingCost\" >= 0 AND \"Total\" = \"Subtotal\" + \"ShippingCost\"");
        });

        builder.HasKey(o => o.Id);

        builder.Property(o => o.Number).IsRequired().HasMaxLength(20);
        builder.HasIndex(o => o.Number).IsUnique();

        // Text, like UserRole: readable in Supabase Studio, safe to reorder.
        builder.Property(o => o.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.Property(o => o.Subtotal).HasPrecision(10, 2);
        builder.Property(o => o.ShippingCost).HasPrecision(10, 2);
        builder.Property(o => o.Total).HasPrecision(10, 2);

        builder.Property(o => o.PaymentSessionId).HasMaxLength(255);
        builder.HasIndex(o => o.PaymentSessionId).IsUnique();
        builder.Property(o => o.PaymentReference).HasMaxLength(255);

        // Columns of the order's own row ("ShippingAddress_City"...): the
        // address is a copy, it has no identity of its own.
        builder.ComplexProperty(o => o.ShippingAddress, address =>
        {
            address.Property(a => a.RecipientName).IsRequired().HasMaxLength(120);
            address.Property(a => a.Line1).IsRequired().HasMaxLength(200);
            address.Property(a => a.Line2).HasMaxLength(200);
            address.Property(a => a.City).IsRequired().HasMaxLength(100);
            address.Property(a => a.State).IsRequired().HasMaxLength(100);
            address.Property(a => a.PostalCode).IsRequired().HasMaxLength(20);
            address.Property(a => a.Country).IsRequired().HasMaxLength(100);
            address.Property(a => a.Phone).HasMaxLength(30);
        });

        // Order history: a customer's orders, newest first.
        builder.HasIndex(o => new { o.UserId, o.CreatedAt });
        // The cleanup job looks for unpaid orders whose hold ran out.
        builder.HasIndex(o => new { o.Status, o.ReservedUntil });

        // Restrict: orders are financial records. An account that has
        // ordered is deactivated, never deleted out from under its orders.
        builder.HasOne(o => o.User)
            .WithMany()
            .HasForeignKey(o => o.UserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> builder)
    {
        builder.ToTable("OrderItems", table =>
        {
            table.HasCheckConstraint("CK_OrderItems_Quantity", "\"Quantity\" > 0");
        });

        builder.HasKey(i => i.Id);

        builder.Property(i => i.ProductSlug).IsRequired().HasMaxLength(200);
        builder.Property(i => i.ProductName).IsRequired().HasMaxLength(200);
        builder.Property(i => i.BrandName).IsRequired().HasMaxLength(100);
        builder.Property(i => i.Size).IsRequired().HasMaxLength(50);
        builder.Property(i => i.Sku).IsRequired().HasMaxLength(50);
        builder.Property(i => i.ImagePath).HasMaxLength(500);
        builder.Property(i => i.ImageAltText).HasMaxLength(300);
        builder.Property(i => i.UnitPrice).HasPrecision(10, 2);
        builder.Property(i => i.LineTotal).HasPrecision(10, 2);

        builder.HasOne(i => i.Order)
            .WithMany(o => o.Items)
            .HasForeignKey(i => i.OrderId)
            .OnDelete(DeleteBehavior.Cascade);

        // SetNull: deleting a variant from the catalog must not delete or
        // block the orders it appears in; the line keeps its copied details.
        builder.HasOne(i => i.ProductVariant)
            .WithMany()
            .HasForeignKey(i => i.ProductVariantId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
