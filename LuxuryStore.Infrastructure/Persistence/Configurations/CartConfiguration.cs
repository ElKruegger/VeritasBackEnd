using LuxuryStore.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LuxuryStore.Infrastructure.Persistence.Configurations;

public class CartConfiguration : IEntityTypeConfiguration<Cart>
{
    public void Configure(EntityTypeBuilder<Cart> builder)
    {
        builder.ToTable("Carts", table =>
            // Exactly one owner: a user or a guest token, never both, never
            // neither (an ownerless bag could never be found again).
            table.HasCheckConstraint(
                "CK_Carts_SingleOwner",
                "(\"UserId\" IS NULL) <> (\"GuestTokenHash\" IS NULL)"));

        builder.HasKey(c => c.Id);
        builder.Property(c => c.GuestTokenHash).HasMaxLength(128); // SHA-256 hex is 64 chars

        // One bag per user and per guest token. Unique indexes in PostgreSQL
        // allow any number of NULLs, so guest bags (UserId NULL) and user
        // bags (GuestTokenHash NULL) don't collide.
        builder.HasIndex(c => c.UserId).IsUnique();
        builder.HasIndex(c => c.GuestTokenHash).IsUnique();
        // The cleanup job looks for idle guest bags.
        builder.HasIndex(c => c.LastActivityAt);

        builder.HasOne(c => c.User)
            .WithMany()
            .HasForeignKey(c => c.UserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class CartItemConfiguration : IEntityTypeConfiguration<CartItem>
{
    public void Configure(EntityTypeBuilder<CartItem> builder)
    {
        builder.ToTable("CartItems", table =>
            table.HasCheckConstraint("CK_CartItems_Quantity", "\"Quantity\" > 0"));

        builder.HasKey(i => i.Id);

        // A variant appears once per bag: adding it again raises the quantity.
        builder.HasIndex(i => new { i.CartId, i.ProductVariantId }).IsUnique();

        builder.HasOne(i => i.Cart)
            .WithMany(c => c.Items)
            .HasForeignKey(i => i.CartId)
            .OnDelete(DeleteBehavior.Cascade);

        // A variant removed from the catalog leaves the bags it was in.
        builder.HasOne(i => i.ProductVariant)
            .WithMany()
            .HasForeignKey(i => i.ProductVariantId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
