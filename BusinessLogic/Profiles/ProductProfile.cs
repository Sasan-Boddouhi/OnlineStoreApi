using Application.Entities;
using AutoMapper;
using BusinessLogic.Common.Mapping;
using BusinessLogic.DTOs.Product;

namespace BusinessLogic.Profiles;

public class ProductProfile : Profile
{
    public ProductProfile()
    {
        CreateMap<Product, ProductDto>()
            .ForMember(dest => dest.SubcategoryName,
                opt => opt.MapFrom(src => src.Subcategory != null ? src.Subcategory.SubcategoryName : null))
            .ForMember(dest => dest.CategoryId,
                opt => opt.MapFrom(src => src.CategoryId ?? (src.Subcategory != null ? src.Subcategory.CategoryId : 0)))
            .ForMember(dest => dest.CategoryName,
                opt => opt.MapFrom(src => src.Category != null
                    ? src.Category.CategoryName
                    : (src.Subcategory != null && src.Subcategory.Category != null
                        ? src.Subcategory.Category.CategoryName
                        : null)))
            .ForMember(dest => dest.CategorySlug,
                opt => opt.MapFrom(src => src.Category != null
                    ? src.Category.Slug
                    : (src.Subcategory != null && src.Subcategory.Category != null
                        ? src.Subcategory.Category.Slug
                        : null)))
            .ForMember(dest => dest.CategoryPath, opt => opt.Ignore())
            .ForMember(dest => dest.MinCompareAtPrice, opt => opt.Ignore())
            .ForMember(dest => dest.MaxDiscountPercent, opt => opt.Ignore())
            .ForMember(dest => dest.Specs, opt => opt.Ignore())
            .ForMember(dest => dest.Tags, opt => opt.Ignore())
            // Batch 61: همان محاسبه‌های پروجکشن، برای نگاشت درون‌حافظه‌ای.
            .ForMember(dest => dest.MinPrice, opt => opt.MapFrom(src => src.Variants
                .Where(v => v.IsActive)
                .SelectMany(v => v.Listings)
                .Where(l => l.Status == SellerProductStatus.Active
                            && l.Seller != null
                            && l.Seller.Status == SellerStatus.Approved
                            && l.Seller.IsActive)
                .Select(l => (decimal?)l.Price)
                .Min()))
            .ForMember(dest => dest.SellerCount, opt => opt.MapFrom(src => src.Variants
                .Where(v => v.IsActive)
                .SelectMany(v => v.Listings)
                .Where(l => l.Status == SellerProductStatus.Active
                            && l.Seller != null
                            && l.Seller.Status == SellerStatus.Approved
                            && l.Seller.IsActive)
                .Select(l => l.SellerId)
                .Distinct()
                .Count()))
            .ForMember(dest => dest.InStock, opt => opt.MapFrom(src => src.Variants.Any(v => v.IsActive && v.Listings.Any(l =>
                l.Status == SellerProductStatus.Active
                && l.Seller != null
                && l.Seller.Status == SellerStatus.Approved
                && l.Seller.IsActive
                && l.Inventories.Any(inv => inv.IsActive && inv.Quantity > 0)))))
            .ForMember(dest => dest.PrimaryImageUrl, opt => opt.MapFrom(src => src.Images
                .OrderByDescending(i => i.IsPrimary)
                .ThenBy(i => i.SortOrder)
                .ThenBy(i => i.ProductImageId)
                .Select(i => i.Url)
                .FirstOrDefault()));

        // Phase 6 — واریانت‌ها و مقادیر ویژگی‌هایشان.
        CreateMap<ProductVariant, ProductVariantDto>()
            .ForMember(dest => dest.Attributes, opt => opt.MapFrom(src => src.AttributeValues));

        CreateMap<SellerProduct, VariantListingDto>()
            .ForMember(dest => dest.SellerStoreName, opt => opt.MapFrom(src => src.Seller != null ? src.Seller.StoreName : string.Empty))
            .ForMember(dest => dest.AvailableQuantity, opt => opt.MapFrom(src => src.Inventories != null ? src.Inventories.Where(inv => inv.IsActive).Sum(inv => inv.Quantity) : 0m))
            .ForMember(dest => dest.DiscountPercent, opt => opt.MapFrom(src =>
                src.CompareAtPrice.HasValue
                && src.CompareAtPrice.Value > src.Price
                && (!src.SaleStartsAtUtc.HasValue || src.SaleStartsAtUtc.Value <= DateTime.UtcNow)
                && (!src.SaleEndsAtUtc.HasValue || src.SaleEndsAtUtc.Value >= DateTime.UtcNow)
                    ? (int?)Math.Clamp((int)Math.Round((double)((src.CompareAtPrice.Value - src.Price) / src.CompareAtPrice.Value * 100m)), 1, 99)
                    : null));

        CreateMap<ProductAttributeValue, VariantAttributeDto>()
            .ForMember(dest => dest.Name,
                opt => opt.MapFrom(src => src.Attribute != null ? src.Attribute.Name : string.Empty))
            .ForMember(dest => dest.Type,
                opt => opt.MapFrom(src => src.Attribute != null ? src.Attribute.Type : AttributeType.Text));

        CreateMap<CreateProductDto, Product>()
            .ConfigureDbDestination()
            .ForMember(dest => dest.ProductId, opt => opt.Ignore())
            .ForMember(dest => dest.Slug, opt => opt.Ignore())
            .ForMember(dest => dest.NormalizedSearchText, opt => opt.Ignore())
            .ForMember(dest => dest.SubcategoryId, opt =>
            {
                opt.PreCondition(src => src.SubcategoryId.HasValue);
                opt.MapFrom(src => src.SubcategoryId);
            })
            .ForMember(dest => dest.CategoryId, opt => opt.MapFrom(src => src.CategoryId))
            .ForMember(dest => dest.BrandId, opt => opt.MapFrom(src => src.BrandId))
            .ForMember(dest => dest.IsActive, opt => opt.MapFrom(src => true))
            .ForMember(dest => dest.AverageRating, opt => opt.Ignore())
            .ForMember(dest => dest.ReviewCount, opt => opt.Ignore());

        CreateMap<UpdateProductDto, Product>()
            .ConfigureDbDestination()
            .ForMember(dest => dest.Slug, opt => opt.Ignore())
            .ForMember(dest => dest.NormalizedSearchText, opt => opt.Ignore())
            .ForMember(dest => dest.ShortDescription, opt =>
            {
                opt.PreCondition(src => src.ShortDescription != null);
                opt.MapFrom(src => src.ShortDescription);
            })
            .ForMember(dest => dest.FullDescription, opt =>
            {
                opt.PreCondition(src => src.FullDescription != null);
                opt.MapFrom(src => src.FullDescription);
            })
            .ForMember(dest => dest.MetaTitle, opt =>
            {
                opt.PreCondition(src => src.MetaTitle != null);
                opt.MapFrom(src => src.MetaTitle);
            })
            .ForMember(dest => dest.MetaDescription, opt =>
            {
                opt.PreCondition(src => src.MetaDescription != null);
                opt.MapFrom(src => src.MetaDescription);
            })
            .ForMember(dest => dest.SizeGuideOrSpecJson, opt =>
            {
                opt.PreCondition(src => src.SizeGuideOrSpecJson != null);
                opt.MapFrom(src => src.SizeGuideOrSpecJson);
            })
            .ForMember(dest => dest.SubcategoryId, opt =>
            {
                opt.PreCondition(src => src.SubcategoryId.HasValue);
                opt.MapFrom(src => src.SubcategoryId);
            })
            .ForMember(dest => dest.CategoryId, opt =>
            {
                opt.PreCondition(src => src.CategoryId.HasValue);
                opt.MapFrom(src => src.CategoryId);
            })
            .ForMember(dest => dest.BrandId, opt =>
            {
                opt.PreCondition(src => src.BrandId.HasValue || src.ClearBrand);
                opt.MapFrom(src => src.ClearBrand ? null : src.BrandId);
            })
            .ForMember(dest => dest.IsActive, opt =>
            {
                opt.PreCondition(src => src.IsActive.HasValue);
                opt.MapFrom(src => src.IsActive!.Value);
            })
            .ForMember(dest => dest.Unit, opt =>
            {
                opt.PreCondition(src => src.Unit.HasValue);
                opt.MapFrom(src => src.Unit!.Value);
            })
            .ForMember(dest => dest.AverageRating, opt => opt.Ignore())
            .ForMember(dest => dest.ReviewCount, opt => opt.Ignore());

        CreateMap<UpdateProductVariantDto, ProductVariant>()
            .ConfigureDbDestination()
            .ForMember(dest => dest.VariantId, opt => opt.Ignore())
            .ForMember(dest => dest.ProductId, opt => opt.Ignore())
            .ForMember(dest => dest.AttributeValues, opt => opt.Ignore());

        CreateMap<CreateProductVariantDto, ProductVariant>()
            .ConfigureDbDestination()
            .ForMember(dest => dest.VariantId, opt => opt.Ignore())
            .ForMember(dest => dest.Product, opt => opt.Ignore())
            .ForMember(dest => dest.AttributeValues, opt => opt.Ignore());
    }
}