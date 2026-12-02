using LuxuryStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxuryStore.Infrastructure.Persistence.Configurations;

public class ProductVariantConfiguration : IEntityTypeConfiguration<ProductVariant>
{
    public void Configure(EntityTypeBuilder<ProductVariant> builder)
    {
        // Stock is held by checkout with a conditional UPDATE that never goes
        // below zero (OrderRepository.TryReserveStockAsync); the constraint is
        // the database's own guarantee that nothing else ever does either.
        builder.ToTable("ProductVariants", table =>
            table.HasCheckConstraint("CK_ProductVariants_StockQuantity", "\"StockQuantity\" >= 0"));
        builder.HasKey(v => v.Id);

        builder.Property(v => v.Sku).IsRequired().HasMaxLength(50);
        builder.Property(v => v.VariantLabel).IsRequired().HasMaxLength(50);
        builder.Property(v => v.PriceOverride).HasPrecision(10, 2);

        builder.HasIndex(v => v.Sku).IsUnique();

        // Cascade here (unlike Product -> Brand/Category): a variant has no
        // meaning without its product, so deleting the product should take
        // its variants with it.
        builder.HasOne(v => v.Product)
            .WithMany(p => p.Variants)
            .HasForeignKey(v => v.ProductId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
