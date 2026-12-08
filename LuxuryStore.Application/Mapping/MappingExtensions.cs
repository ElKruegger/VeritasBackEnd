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
        Role = user.Role.ToString(),
        EmailConfirmed = user.EmailConfirmedAt is not null
    };

    // Expects each line's ProductVariant -> Product -> Brand and the
    // product's Images to be loaded (ICartRepository.GetItemsWithDetailsAsync).
    public static CartItemDto ToDto(this CartItem item, IImageUrlResolver urls)
    {
        var variant = item.ProductVariant;
        var product = variant.Product;
        var image = variant.LineImage();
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
        var subtotal = lines.Sum(l => l.LineTotal);
        var shipping = CheckoutRules.ShippingCostFor(subtotal);
        return new CartDto
        {
            Items = lines,
            ItemCount = lines.Sum(l => l.Quantity),
            Subtotal = subtotal,
            ShippingCost = shipping,
            Total = subtotal + shipping,
            HasUnavailableItems = lines.Any(l => !l.IsAvailable)
        };
    }

    /// <summary>
    /// The image a bag line shows: this size's own shot first, then
    /// product-wide shots, in gallery order. Expects the product's Images.
    /// </summary>
    public static ProductImage? LineImage(this ProductVariant variant) =>
        variant.Product.Images
            .OrderBy(i => i.VariantId != variant.Id)
            .ThenBy(i => i.VariantId.HasValue)
            .ThenBy(i => i.SortOrder)
            .FirstOrDefault();

    public static AddressDto ToDto(this Address address) => new()
    {
        Id = address.Id,
        RecipientName = address.RecipientName,
        Line1 = address.Line1,
        Line2 = address.Line2,
        City = address.City,
        State = address.State,
        PostalCode = address.PostalCode,
        Country = address.Country,
        Phone = address.Phone,
        IsDefault = address.IsDefault
    };

    /// <summary>Copies the fields of a SaveAddressDto onto an address (all but IsDefault).</summary>
    public static void Apply(this Address address, SaveAddressDto dto)
    {
        address.RecipientName = dto.RecipientName.Trim();
        address.Line1 = dto.Line1.Trim();
        address.Line2 = string.IsNullOrWhiteSpace(dto.Line2) ? null : dto.Line2.Trim();
        address.City = dto.City.Trim();
        address.State = dto.State.Trim();
        address.PostalCode = dto.PostalCode.Trim();
        address.Country = dto.Country;
        address.Phone = string.IsNullOrWhiteSpace(dto.Phone) ? null : dto.Phone.Trim();
    }

    /// <summary>The address as an order keeps it: a copy.</summary>
    public static ShippingAddress ToShippingAddress(this Address address) => new()
    {
        RecipientName = address.RecipientName,
        Line1 = address.Line1,
        Line2 = address.Line2,
        City = address.City,
        State = address.State,
        PostalCode = address.PostalCode,
        Country = address.Country,
        Phone = address.Phone
    };

    // Expects the order's Items to be loaded.
    public static OrderDto ToDto(this Order order, IImageUrlResolver urls) => new()
    {
        Id = order.Id,
        Number = order.Number,
        Status = order.Status,
        CreatedAt = order.CreatedAt,
        PaidAt = order.PaidAt,
        CancelledAt = order.CancelledAt,
        Subtotal = order.Subtotal,
        ShippingCost = order.ShippingCost,
        Total = order.Total,
        ShippingAddress = new ShippingAddressDto
        {
            RecipientName = order.ShippingAddress.RecipientName,
            Line1 = order.ShippingAddress.Line1,
            Line2 = order.ShippingAddress.Line2,
            City = order.ShippingAddress.City,
            State = order.ShippingAddress.State,
            PostalCode = order.ShippingAddress.PostalCode,
            Country = order.ShippingAddress.Country,
            Phone = order.ShippingAddress.Phone
        },
        Items = order.Items
            .OrderBy(i => i.CreatedAt)
            .Select(i => new OrderItemDto
            {
                Id = i.Id,
                ProductSlug = i.ProductSlug,
                ProductName = i.ProductName,
                BrandName = i.BrandName,
                Size = i.Size,
                ImageUrl = i.ImagePath is null ? null : urls.Resolve(i.ImagePath, i.ImageAltText ?? i.ProductName),
                ImageAltText = i.ImageAltText,
                UnitPrice = i.UnitPrice,
                Quantity = i.Quantity,
                LineTotal = i.LineTotal
            })
            .ToList()
    };

    // Expects the order's Items to be loaded.
    public static OrderSummaryDto ToSummaryDto(this Order order, IImageUrlResolver urls)
    {
        var first = order.Items.OrderBy(i => i.CreatedAt).FirstOrDefault();
        return new OrderSummaryDto
        {
            Id = order.Id,
            Number = order.Number,
            Status = order.Status,
            CreatedAt = order.CreatedAt,
            Total = order.Total,
            ItemCount = order.Items.Sum(i => i.Quantity),
            ImageUrl = first?.ImagePath is null ? null : urls.Resolve(first.ImagePath, first.ImageAltText ?? first.ProductName),
            ImageAltText = first?.ImageAltText
        };
    }
}
