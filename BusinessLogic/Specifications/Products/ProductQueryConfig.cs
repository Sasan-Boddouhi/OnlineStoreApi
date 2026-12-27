using Application.Entities;
using BusinessLogic.DTOs.Media;
using BusinessLogic.DTOs.Product;
using System;
using System.Linq.Expressions;

namespace BusinessLogic.Specifications.Products;

public static class ProductQueryConfig
{
    public static readonly string[] AllowedFields =
    {
        "name",
        "slug",
        "description",
        "subcategory.subcategoryname",
        "isactive",
        "brandid",
        "brand.name",
        "brand.slug"
    };

    // پروجکشن کامل (با دسته‌بندی و زیردسته‌بندی و برند)
    // ProductQueryConfig.cs
    public static Expression<Func<Product, ProductDto>> Projection =>
        p => new ProductDto
        {
            ProductId = p.ProductId,
            Name = p.Name,
            Slug = p.Slug,
            Description = p.Description,
            ShortDescription = p.ShortDescription,
            FullDescription = p.FullDescription,
            MetaTitle = p.MetaTitle,
            MetaDescription = p.MetaDescription,
            SizeGuideOrSpecJson = p.SizeGuideOrSpecJson,
            SubcategoryId = p.SubcategoryId,
            SubcategoryName = p.Subcategory != null ? p.Subcategory.SubcategoryName : string.Empty,
            CategoryId = p.CategoryId ?? (p.Subcategory != null ? p.Subcategory.CategoryId : 0),
            CategoryName = p.Category != null
                ? p.Category.CategoryName
                : (p.Subcategory != null && p.Subcategory.Category != null
                    ? p.Subcategory.Category.CategoryName
                    : string.Empty),
            CategorySlug = p.Category != null
                ? p.Category.Slug
                : (p.Subcategory != null && p.Subcategory.Category != null
                    ? p.Subcategory.Category.Slug
                    : null),
            BrandId = p.BrandId,
            BrandName = p.Brand != null ? p.Brand.Name : null,
            IsActive = p.IsActive,
            Unit = p.Unit,

            // Batch 61: قیمت/موجودی/تعداد فروشنده/تصویر شاخص از پیشنهادها و گالری محاسبه می‌شوند.
            // SQLite نه Min و نه ORDER BY روی decimal را پشتیبانی می‌کند؛ مرتب‌سازی روی double انجام
            // و سپس به decimal برگردانده می‌شود (همان روش موجود برای قیمت پیشنهادها).
            MinPrice = p.Variants
                .Where(v => v.IsActive)
                .SelectMany(v => v.Listings)
                .Where(l => l.Status == SellerProductStatus.Active
                            && l.Seller != null
                            && l.Seller.Status == SellerStatus.Approved
                            && l.Seller.IsActive)
                .OrderBy(l => (double)l.Price)
                .Select(l => (decimal?)(double)l.Price)
                .FirstOrDefault(),
            SellerCount = p.Variants
                .Where(v => v.IsActive)
                .SelectMany(v => v.Listings)
                .Where(l => l.Status == SellerProductStatus.Active
                            && l.Seller != null
                            && l.Seller.Status == SellerStatus.Approved
                            && l.Seller.IsActive)
                .Select(l => l.SellerId)
                .Distinct()
                .Count(),
            InStock = p.Variants.Any(v => v.IsActive && v.Listings.Any(l =>
                l.Status == SellerProductStatus.Active
                && l.Seller != null
                && l.Seller.Status == SellerStatus.Approved
                && l.Seller.IsActive
                && l.Inventories.Any(inv => inv.IsActive && inv.Quantity > 0))),
            PrimaryImageUrl = p.Images
                .OrderByDescending(i => i.IsPrimary)
                .ThenBy(i => i.SortOrder)
                .ThenBy(i => i.ProductImageId)
                .Select(i => i.Url)
                .FirstOrDefault(),
            Images = p.Images
                .OrderBy(i => i.SortOrder)
                .ThenBy(i => i.ProductImageId)
                .Select(i => new ProductImageDto
                {
                    ProductImageId = i.ProductImageId,
                    ProductId = i.ProductId,
                    Url = i.Url,
                    Alt = i.Alt,
                    SortOrder = i.SortOrder,
                    IsPrimary = i.IsPrimary,
                    VariantId = i.VariantId
                })
                .ToList(),
            Variants = p.Variants
                .OrderBy(v => v.VariantId)
                .Select(v => new ProductVariantDto
                {
                    VariantId = v.VariantId,
                    ProductId = v.ProductId,
                    Name = v.Name,
                    Sku = v.Sku,
                    Barcode = v.Barcode,
                    IsActive = v.IsActive,
                    WeightGrams = v.WeightGrams,
                    LengthCm = v.LengthCm,
                    WidthCm = v.WidthCm,
                    HeightCm = v.HeightCm,
                    Attributes = v.AttributeValues
                        .OrderBy(av => av.AttributeId)
                        .Select(av => new VariantAttributeDto
                        {
                            AttributeId = av.AttributeId,
                            Name = av.Attribute != null ? av.Attribute.Name : string.Empty,
                            Type = av.Attribute != null ? av.Attribute.Type : AttributeType.Text,
                            Value = av.Value
                        })
                        .ToList(),
                    Listings = v.Listings
                        .Where(l => l.Status == SellerProductStatus.Active
                                 && l.Seller != null
                                 && l.Seller.Status == SellerStatus.Approved
                                 && l.Seller.IsActive
                                 && l.Inventories.Any(inv => inv.IsActive && inv.Quantity > 0))
                        .Select(l => new VariantListingDto
                        {
                            ListingId = l.ListingId,
                            SellerId = l.SellerId,
                            SellerStoreName = l.Seller != null ? l.Seller.StoreName : string.Empty,
                            Price = l.Price,
                            CompareAtPrice = l.CompareAtPrice,
                            SaleStartsAtUtc = l.SaleStartsAtUtc,
                            SaleEndsAtUtc = l.SaleEndsAtUtc,
                            AvailableQuantity = (decimal)l.Inventories.Where(inv => inv.IsActive).Sum(inv => (double)inv.Quantity)
                        })
                        .OrderBy(l => (double)l.Price)
                        .ToList()
                })
                .ToList(),

            // Phase 9 (R33): از ستون کش‌شده خوانده می‌شود، نه زیرکوئری AVG/COUNT.
            // تازگی این دو عدد مسئولیت ReviewRatingCacheService است.
            AverageRating = p.AverageRating,

            ReviewCount = p.ReviewCount
        };
}