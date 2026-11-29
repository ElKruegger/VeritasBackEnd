using LuxuryStore.Application.Common;
using LuxuryStore.Application.DTOs;
using LuxuryStore.Application.Interfaces;
using LuxuryStore.Domain.Entities;

namespace LuxuryStore.Application.Mapping;

/// <summary>
/// Hand-written entity -&gt; DTO conversions.
///
/// This intentionally does NOT use a mapping library (AutoMapper, Mapster,
/// etc.). AutoMapper moved to a commercial license for larger orgs in late
/// 2024, and while that doesn't affect a solo project, the bigger reason is
/// that at this size explicit mapping is simply easier to trust: no
/// reflection magic, no silently-null field because a navigation property
/// wasn't Include()'d, and anyone reading a service can see exactly how its
/// DTO gets built without opening a separate mapping-profile file. A mapping
/// library becomes worth its cost once the number of DTOs grows a lot and
/// the boilerplate here starts to hurt — Mapster (MIT-licensed, no
/// reflection at runtime — it source-generates the mapping code) would be
/// the natural upgrade at that point.
/// </summary>
public static class MappingExtensions
{
    public static BrandDto ToDto(this Brand brand) => new()
    {
        Id = brand.Id,
        Name = brand.Name,
        Slug = brand.Slug,
        LogoUrl = brand.LogoUrl,
        IsActive = brand.IsActive
    };

    public static CategoryDto ToDto(this Category category) => new()
    {
        Id = category.Id,
        Name = category.Name,
        Slug = category.Slug,
        Description = category.Description,
        IsActive = category.IsActive
    };

    // Expects variant.Product to be loaded (either via Include, or fixed up
    // manually after an insert/update — see ProductService) so EffectivePrice
    // can fall back to the parent product's BasePrice.
    public static ProductVariantDto ToDto(this ProductVariant variant) => new()
    {
        Id = variant.Id,
        Sku = variant.Sku,
        VariantLabel = variant.VariantLabel,
        EffectivePrice = variant.PriceOverride ?? variant.Product.BasePrice,
        StockQuantity = variant.StockQuantity,
        IsActive = variant.IsActive
    };

    public static ProductImageDto ToDto(this ProductImage image, IImageUrlResolver urls) => new()
    {
        Id = image.Id,
        Url = urls.Resolve(image.Path, image.AltText),
        AltText = image.AltText,
        SortOrder = image.SortOrder,
        VariantId = image.VariantId
    };

    // Full detail shape — expects Brand, Category, Variants and Images to be
    // loaded (see IProductRepository.GetByIdWithDetailsAsync / GetBySlugWithDetailsAsync).
    public static ProductDto ToDto(this Product product, IImageUrlResolver urls) => new()
    {
        Id = product.Id,
        Name = product.Name,
        Slug = product.Slug,
        Description = product.Description,
        BasePrice = product.BasePrice,
        IsActive = product.IsActive,
        Brand = product.Brand.ToDto(),
        Category = product.Category.ToDto(),
        Images = product.Images
            .OrderBy(i => i.SortOrder)
            .Select(i => i.ToDto(urls))
            .ToList(),
        Variants = product.Variants
            .OrderBy(v => v.CreatedAt) // insertion order: sizes are entered smallest-first
            .Select(v => v.ToDto())
            .ToList()
    };

    // Lightweight shape for catalog grids — expects Brand, Category, the
    // primary image and the in-stock variants to be loaded (the listing
    // queries of IProductRepository load only the first image and at most
    // one in-stock variant per product).
    public static ProductListItemDto ToListItemDto(this Product product, IImageUrlResolver urls)
    {
        var primary = product.Images
            .OrderBy(i => i.VariantId.HasValue) // product-wide shots first
            .ThenBy(i => i.SortOrder)
            .FirstOrDefault();

        return new ProductListItemDto
        {
            Id = product.Id,
            Name = product.Name,
            Slug = product.Slug,
            BasePrice = product.BasePrice,
            BrandName = product.Brand.Name,
            CategoryName = product.Category.Name,
            PrimaryImageUrl = primary is null ? null : urls.Resolve(primary.Path, primary.AltText),
            PrimaryImageAltText = primary?.AltText,
            // The listing queries load at most one in-stock variant per
            // product, so "any loaded variant that is buyable" is the answer.
            InStock = product.Variants.Any(v => v.IsActive && v.StockQuantity > 0)
        };
    }

    public static UserDto ToDto(this User user) => new()
    {
        Id = user.Id,
        Email = user.Email,
        FirstName = user.FirstName,
        LastName = user.LastName,
        Role = user.Role.ToString()
    };

    // Expects each line's ProductVariant -> Product -> Brand and the
    // product's Images to be loaded (ICartRepository.GetItemsWithDetailsAsync).
    public static CartItemDto ToDto(this CartItem item, IImageUrlResolver urls)
    {
        var variant = item.ProductVariant;
        var product = variant.Product;
        var image = product.Images
            .OrderBy(i => i.VariantId != variant.Id) // this size's own shot first
            .ThenBy(i => i.VariantId.HasValue)       // then product-wide shots
            .ThenBy(i => i.SortOrder)
            .FirstOrDefault();
        var unitPrice = variant.PriceOverride ?? product.BasePrice;
        var maxQuantity = CartRules.Limit(variant);

        return new CartItemDto
        {
            Id = item.Id,
            VariantId = variant.Id,
            ProductId = product.Id,
            ProductSlug = product.Slug,
            ProductName = product.Name,
            BrandName = product.Brand.Name,
            Size = variant.VariantLabel,
            ImageUrl = image is null ? null : urls.Resolve(image.Path, image.AltText),
            ImageAltText = image?.AltText,
            UnitPrice = unitPrice,
            Quantity = item.Quantity,
            LineTotal = unitPrice * item.Quantity,
            MaxQuantity = maxQuantity,
            IsAvailable = item.Quantity <= maxQuantity
        };
    }

    public static CartDto ToCartDto(this IEnumerable<CartItem> items, IImageUrlResolver urls)
    {
        var lines = items.Select(i => i.ToDto(urls)).ToList();
        return new CartDto
        {
            Items = lines,
            ItemCount = lines.Sum(l => l.Quantity),
            Subtotal = lines.Sum(l => l.LineTotal),
            HasUnavailableItems = lines.Any(l => !l.IsAvailable)
        };
    }
}
