using Application.Common.Helpers;
using Application.Entities;
using Application.Interfaces;
using BusinessLogic.DTOs.Search;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BusinessLogic.Services.Implementations;

/// <summary>Phase 17 (Batch 102) — پیاده‌سازی پیشنهاد جست‌وجوی لحظه‌ای برای نوار جست‌وجوی فروشگاه.</summary>
public sealed class SearchSuggestService : ISearchSuggestService
{
    private readonly IUnitOfWork _unitOfWork;

    public SearchSuggestService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<SearchSuggestionsDto> SuggestAsync(
        string? query,
        int limit = 6,
        CancellationToken cancellationToken = default)
    {
        var raw = query?.Trim() ?? string.Empty;
        var result = new SearchSuggestionsDto { Query = raw };
        if (raw.Length < 1)
            return result;

        var normalized = PersianTextNormalizer.Normalize(raw);
        if (string.IsNullOrEmpty(normalized))
            return result;

        var take = Math.Clamp(limit, 1, 15);
        var secondaryTake = Math.Min(5, take);

        var categories = await _unitOfWork.Repository<ProductCategory>()
            .Query()
            .AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.DisplayOrder)
            .ThenBy(c => c.CategoryName)
            .Select(c => new { c.CategoryId, c.CategoryName, c.Slug })
            .ToListAsync(cancellationToken);

        result.Categories = categories
            .Where(c => PersianTextNormalizer.Normalize(c.CategoryName).Contains(normalized, StringComparison.OrdinalIgnoreCase)
                        || c.Slug.Contains(normalized, StringComparison.OrdinalIgnoreCase))
            .Take(secondaryTake)
            .Select(c => new SearchCategorySuggestionDto
            {
                CategoryId = c.CategoryId,
                Name = c.CategoryName,
                Slug = c.Slug
            })
            .ToList();

        var brands = await _unitOfWork.Repository<Brand>()
            .Query()
            .AsNoTracking()
            .Where(b => b.IsActive)
            .OrderBy(b => b.Name)
            .Select(b => new { b.BrandId, b.Name, b.Slug })
            .ToListAsync(cancellationToken);

        result.Brands = brands
            .Where(b => PersianTextNormalizer.Normalize(b.Name).Contains(normalized, StringComparison.OrdinalIgnoreCase)
                        || b.Slug.Contains(normalized, StringComparison.OrdinalIgnoreCase))
            .Take(secondaryTake)
            .Select(b => new SearchBrandSuggestionDto
            {
                BrandId = b.BrandId,
                Name = b.Name,
                Slug = b.Slug
            })
            .ToList();

        result.Products = await _unitOfWork.Repository<Product>()
            .Query()
            .AsNoTracking()
            .Where(p => p.IsActive
                        && (p.Name.Contains(raw)
                            || p.Name.Contains(normalized)
                            || (p.NormalizedSearchText != null && p.NormalizedSearchText.Contains(normalized))
                            || (p.Brand != null && (p.Brand.Name.Contains(raw) || p.Brand.Name.Contains(normalized)))
                            || p.Variants.Any(v => v.IsActive && ((v.Sku != null && (v.Sku.Contains(raw) || v.Sku.ToLower().Contains(normalized))) || (v.Barcode != null && (v.Barcode.Contains(raw) || v.Barcode.ToLower().Contains(normalized)))))))
            .OrderByDescending(p => p.AverageRating)
            .ThenByDescending(p => p.ProductId)
            .Take(take)
            .Select(p => new SearchProductSuggestionDto
            {
                ProductId = p.ProductId,
                Name = p.Name,
                Slug = p.Slug,
                PrimaryImageUrl = p.Images
                    .OrderByDescending(i => i.IsPrimary)
                    .ThenBy(i => i.SortOrder)
                    .Select(i => i.Url)
                    .FirstOrDefault(),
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
                InStock = p.Variants.Any(v => v.IsActive && v.Listings.Any(l =>
                    l.Status == SellerProductStatus.Active
                    && l.Seller != null
                    && l.Seller.Status == SellerStatus.Approved
                    && l.Seller.IsActive
                    && l.Inventories.Any(inv => inv.IsActive && inv.Quantity > 0)))
            })
            .ToListAsync(cancellationToken);

        return result;
    }
}