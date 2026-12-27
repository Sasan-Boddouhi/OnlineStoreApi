using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Merchandising;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using BusinessLogic.Specifications.Products;
using Microsoft.EntityFrameworkCore;

namespace BusinessLogic.Services.Implementations;

/// <summary>Phase 17 (Batch 101) — پیاده‌سازی کالکشن‌ها/کمپین‌ها، برچسب‌ها و پیشنهاد کالاهای مرتبط/مکمل.</summary>
public sealed class MerchandisingService : IMerchandisingService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICacheService? _cache;
    private readonly TimeProvider _timeProvider;

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public MerchandisingService(
        IUnitOfWork unitOfWork,
        ICacheService? cache = null,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _cache = cache;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    #region Collections / Campaigns

    public async Task<IReadOnlyList<ProductCollectionDto>> GetPublicCollectionsAsync(CancellationToken cancellationToken = default)
    {
        var now = UtcNow;
        var list = await _unitOfWork.Repository<ProductCollection>()
            .Query()
            .AsNoTracking()
            .Where(c => c.IsActive
                        && (c.StartsAtUtc == null || c.StartsAtUtc <= now)
                        && (c.EndsAtUtc == null || c.EndsAtUtc >= now))
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.ProductCollectionId)
            .Select(c => new ProductCollectionDto
            {
                ProductCollectionId = c.ProductCollectionId,
                Title = c.Title,
                Slug = c.Slug,
                Description = c.Description,
                BannerImageUrl = c.BannerImageUrl,
                SortOrder = c.SortOrder,
                StartsAtUtc = c.StartsAtUtc,
                EndsAtUtc = c.EndsAtUtc,
                IsActive = c.IsActive,
                ProductCount = c.Items.Count(i => i.Product.IsActive)
            })
            .ToListAsync(cancellationToken);

        return list;
    }

    public async Task<IReadOnlyList<ProductCollectionDto>> GetAllCollectionsAsync(CancellationToken cancellationToken = default)
    {
        return await _unitOfWork.Repository<ProductCollection>()
            .Query()
            .AsNoTracking()
            .OrderBy(c => c.SortOrder)
            .ThenBy(c => c.ProductCollectionId)
            .Select(c => new ProductCollectionDto
            {
                ProductCollectionId = c.ProductCollectionId,
                Title = c.Title,
                Slug = c.Slug,
                Description = c.Description,
                BannerImageUrl = c.BannerImageUrl,
                SortOrder = c.SortOrder,
                StartsAtUtc = c.StartsAtUtc,
                EndsAtUtc = c.EndsAtUtc,
                IsActive = c.IsActive,
                ProductCount = c.Items.Count(i => i.Product.IsActive)
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<ProductCollectionDetailDto?> GetCollectionBySlugAsync(
        string slug,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(slug))
            return null;

        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var now = UtcNow;
        var normalized = slug.Trim().ToLowerInvariant();

        var collection = await _unitOfWork.Repository<ProductCollection>()
            .Query()
            .AsNoTracking()
            .Where(c => c.Slug == normalized
                        && c.IsActive
                        && (c.StartsAtUtc == null || c.StartsAtUtc <= now)
                        && (c.EndsAtUtc == null || c.EndsAtUtc >= now))
            .Select(c => new ProductCollectionDto
            {
                ProductCollectionId = c.ProductCollectionId,
                Title = c.Title,
                Slug = c.Slug,
                Description = c.Description,
                BannerImageUrl = c.BannerImageUrl,
                SortOrder = c.SortOrder,
                StartsAtUtc = c.StartsAtUtc,
                EndsAtUtc = c.EndsAtUtc,
                IsActive = c.IsActive,
                ProductCount = c.Items.Count(i => i.Product.IsActive)
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (collection is null)
            return null;

        var orderedIds = await _unitOfWork.Repository<ProductCollectionItem>()
            .Query()
            .AsNoTracking()
            .Where(i => i.ProductCollectionId == collection.ProductCollectionId && i.Product.IsActive)
            .OrderBy(i => i.SortOrder)
            .ThenBy(i => i.ProductId)
            .Select(i => i.ProductId)
            .ToListAsync(cancellationToken);

        var pageIds = orderedIds.Skip((pageNumber - 1) * pageSize).Take(pageSize).ToList();
        var products = pageIds.Count == 0
            ? new List<ProductDto>()
            : await LoadProjectedProductsInOrderAsync(pageIds, cancellationToken);

        return new ProductCollectionDetailDto
        {
            Collection = collection,
            Products = new PagedResult<ProductDto>
            {
                Items = products,
                TotalCount = orderedIds.Count,
                PageNumber = pageNumber,
                PageSize = pageSize
            }
        };
    }

    public async Task<ProductCollectionDto> CreateCollectionAsync(
        UpsertProductCollectionDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var repo = _unitOfWork.Repository<ProductCollection>();
        var slug = await ResolveCollectionSlugAsync(dto.Slug, dto.Title, null, cancellationToken);

        var entity = new ProductCollection
        {
            Title = dto.Title.Trim(),
            Slug = slug,
            Description = NormalizeOptional(dto.Description),
            BannerImageUrl = NormalizeOptional(dto.BannerImageUrl),
            SortOrder = dto.SortOrder,
            StartsAtUtc = dto.StartsAtUtc,
            EndsAtUtc = dto.EndsAtUtc,
            IsActive = dto.IsActive
        };

        await repo.AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return MapCollection(entity, 0);
    }

    public async Task<ProductCollectionDto?> UpdateCollectionAsync(
        int id,
        UpsertProductCollectionDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var repo = _unitOfWork.Repository<ProductCollection>();
        var entity = await repo.GetByIdAsync(id, cancellationToken);
        if (entity is null)
            return null;

        entity.Title = dto.Title.Trim();
        if (!string.IsNullOrWhiteSpace(dto.Slug))
            entity.Slug = await ResolveCollectionSlugAsync(dto.Slug, dto.Title, id, cancellationToken);
        entity.Description = NormalizeOptional(dto.Description);
        entity.BannerImageUrl = NormalizeOptional(dto.BannerImageUrl);
        entity.SortOrder = dto.SortOrder;
        entity.StartsAtUtc = dto.StartsAtUtc;
        entity.EndsAtUtc = dto.EndsAtUtc;
        entity.IsActive = dto.IsActive;

        repo.Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var count = await _unitOfWork.Repository<ProductCollectionItem>()
            .Query()
            .AsNoTracking()
            .CountAsync(i => i.ProductCollectionId == id && i.Product.IsActive, cancellationToken);

        return MapCollection(entity, count);
    }

    public async Task<bool> DeleteCollectionAsync(int id, CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<ProductCollection>();
        var entity = await repo.GetByIdAsync(id, cancellationToken);
        if (entity is null)
            return false;

        var itemRepo = _unitOfWork.Repository<ProductCollectionItem>();
        if (itemRepo is not null && await itemRepo.AnyAsync(i => i.ProductCollectionId == id, cancellationToken))
            throw new ConflictException("این کالکشن دارای محصول است؛ ابتدا محصولات آن را خالی کنید.", "COLLECTION_HAS_PRODUCTS");

        repo.Delete(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<ProductCollectionDto?> SetCollectionProductsAsync(
        int id,
        SetCollectionProductsDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var collection = await _unitOfWork.Repository<ProductCollection>().GetByIdAsync(id, cancellationToken);
        if (collection is null)
            return null;

        var distinctIds = dto.ProductIds.Distinct().ToList();
        if (distinctIds.Count > 0)
        {
            var existingIds = await _unitOfWork.Repository<Product>()
                .Query()
                .AsNoTracking()
                .Where(p => distinctIds.Contains(p.ProductId) && p.IsActive)
                .Select(p => p.ProductId)
                .ToListAsync(cancellationToken);

            var missing = distinctIds.Except(existingIds).ToList();
            if (missing.Count > 0)
                throw new UnprocessableEntityException(
                    $"محصولات با شناسهٔ {string.Join(", ", missing)} یافت نشدند یا غیرفعال‌اند.",
                    "INVALID_PRODUCT_ID");
        }

        var itemRepo = _unitOfWork.Repository<ProductCollectionItem>();
        var existing = await itemRepo.ListAsync(
            new Spec<ProductCollectionItem>().Where(i => i.ProductCollectionId == id).AsTracking(),
            cancellationToken);

        foreach (var old in existing)
            itemRepo.Delete(old);

        var order = 1;
        foreach (var productId in distinctIds)
        {
            await itemRepo.AddAsync(new ProductCollectionItem
            {
                ProductCollectionId = id,
                ProductId = productId,
                SortOrder = order++
            }, cancellationToken);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return MapCollection(collection, distinctIds.Count);
    }

    #endregion

    #region Tags

    public async Task<IReadOnlyList<ProductTagDto>> GetAllTagsAsync(CancellationToken cancellationToken = default)
    {
        var tags = await _unitOfWork.Repository<ProductTag>()
            .ListAsync(
                new Spec<ProductTag>().Where(t => t.IsActive).OrderBy(t => t.Name),
                cancellationToken);

        return tags.Select(MapTag).ToList();
    }

    public async Task<ProductTagDto> CreateTagAsync(CreateProductTagDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var name = dto.Name.Trim();
        var repo = _unitOfWork.Repository<ProductTag>();
        if (await repo.AnyAsync(t => t.Name == name, cancellationToken))
            throw new ConflictException($"برچسب «{name}» قبلاً ثبت شده است.", "TAG_NAME_DUPLICATE");

        var slug = string.IsNullOrWhiteSpace(dto.Slug)
            ? ProductSlug.FromName(name)
            : ProductSlug.FromName(dto.Slug);

        if (await repo.AnyAsync(t => t.Slug == slug, cancellationToken))
            throw new ConflictException($"اسلاگ برچسب «{slug}» تکراری است.", "TAG_SLUG_DUPLICATE");

        var entity = new ProductTag
        {
            Name = name,
            Slug = slug,
            ColorHex = string.IsNullOrWhiteSpace(dto.ColorHex) ? null : dto.ColorHex.Trim().ToUpperInvariant(),
            IsActive = true
        };

        await repo.AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return MapTag(entity);
    }

    public async Task<bool> DeleteTagAsync(int id, CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<ProductTag>();
        var entity = await repo.GetByIdAsync(id, cancellationToken);
        if (entity is null)
            return false;

        var linkRepo = _unitOfWork.Repository<ProductTagLink>();
        if (linkRepo is not null && await linkRepo.AnyAsync(l => l.ProductTagId == id, cancellationToken))
            throw new ConflictException("این برچسب به یک یا چند محصول متصل است و قابل حذف نیست.", "TAG_IN_USE");

        repo.Delete(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await BumpProductCacheVersionAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<ProductTagDto>> SetProductTagsAsync(
        int productId,
        SetProductTagsDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var productExists = await _unitOfWork.Repository<Product>()
            .AnyAsync(p => p.ProductId == productId && p.IsActive, cancellationToken);
        if (!productExists)
            throw new NotFoundException("محصول یافت نشد.", "PRODUCT_NOT_FOUND");

        var distinctTagIds = dto.TagIds.Distinct().ToList();
        var tags = distinctTagIds.Count == 0
            ? new List<ProductTag>()
            : (await _unitOfWork.Repository<ProductTag>()
                .ListAsync(new Spec<ProductTag>().Where(t => distinctTagIds.Contains(t.ProductTagId) && t.IsActive), cancellationToken))
                .ToList();

        var missing = distinctTagIds.Except(tags.Select(t => t.ProductTagId)).ToList();
        if (missing.Count > 0)
            throw new UnprocessableEntityException(
                $"برچسب‌های {string.Join(", ", missing)} یافت نشدند.",
                "INVALID_TAG_ID");

        var linkRepo = _unitOfWork.Repository<ProductTagLink>();
        var existing = await linkRepo.ListAsync(
            new Spec<ProductTagLink>().Where(l => l.ProductId == productId).AsTracking(),
            cancellationToken);

        foreach (var old in existing)
            linkRepo.Delete(old);

        foreach (var tagId in distinctTagIds)
        {
            await linkRepo.AddAsync(new ProductTagLink
            {
                ProductId = productId,
                ProductTagId = tagId
            }, cancellationToken);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await BumpProductCacheVersionAsync(cancellationToken, productId);

        return tags.OrderBy(t => t.Name).Select(MapTag).ToList();
    }

    #endregion

    #region Related / Cross-Sell / Up-Sell / Accessories

    public async Task<IReadOnlyList<RelatedProductItemDto>> GetRelatedProductsAsync(
        int productId,
        ProductRelationType? relationType = null,
        int limit = 8,
        CancellationToken cancellationToken = default)
    {
        limit = Math.Clamp(limit, 1, 24);

        var source = await _unitOfWork.Repository<Product>()
            .Query()
            .AsNoTracking()
            .Where(p => p.ProductId == productId && p.IsActive)
            .Select(p => new { p.ProductId, p.CategoryId, p.SubcategoryId, SubcategoryCategoryId = p.Subcategory != null ? (int?)p.Subcategory.CategoryId : null })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException("محصول یافت نشد.", "PRODUCT_NOT_FOUND");

        var query = _unitOfWork.Repository<ProductRelation>()
            .Query()
            .AsNoTracking()
            .Where(r => r.SourceProductId == productId && r.RelatedProduct.IsActive);

        if (relationType.HasValue)
            query = query.Where(r => r.RelationType == relationType.Value);

        var manual = await query
            .OrderBy(r => r.SortOrder)
            .ThenBy(r => r.RelatedProductId)
            .Take(limit)
            .Select(r => new { r.RelatedProductId, r.RelationType })
            .ToListAsync(cancellationToken);

        var results = new List<RelatedProductItemDto>();
        var usedProductIds = new HashSet<int> { productId };

        if (manual.Count > 0)
        {
            var manualIds = manual.Select(m => m.RelatedProductId).Distinct().ToList();
            var dtosById = (await LoadProjectedProductsInOrderAsync(manualIds, cancellationToken))
                .ToDictionary(p => p.ProductId);

            foreach (var item in manual)
            {
                if (dtosById.TryGetValue(item.RelatedProductId, out var dto) && usedProductIds.Add(item.RelatedProductId))
                {
                    results.Add(new RelatedProductItemDto
                    {
                        RelationType = item.RelationType,
                        IsAutomaticFallback = false,
                        Product = dto
                    });
                }
            }
        }

        // اگر کاربر نوع خاصی جز Related نخواسته باشد و لیست کمتر از limit باشد، از همان دسته‌بندی تکمیل می‌کنیم.
        if (results.Count < limit && (relationType is null || relationType == ProductRelationType.Related))
        {
            var remaining = limit - results.Count;
            var targetCategoryId = source.CategoryId ?? source.SubcategoryCategoryId;

            var fallbackIds = await _unitOfWork.Repository<Product>()
                .Query()
                .AsNoTracking()
                .Where(p => p.IsActive
                            && !usedProductIds.Contains(p.ProductId)
                            && (p.CategoryId == targetCategoryId || (p.Subcategory != null && p.Subcategory.CategoryId == targetCategoryId)))
                .OrderByDescending(p => p.AverageRating)
                .ThenByDescending(p => p.CreatedOn)
                .Take(remaining)
                .Select(p => p.ProductId)
                .ToListAsync(cancellationToken);

            if (fallbackIds.Count > 0)
            {
                var fallbackDtos = await LoadProjectedProductsInOrderAsync(fallbackIds, cancellationToken);
                foreach (var dto in fallbackDtos)
                {
                    results.Add(new RelatedProductItemDto
                    {
                        RelationType = ProductRelationType.Related,
                        IsAutomaticFallback = true,
                        Product = dto
                    });
                }
            }
        }

        return results;
    }

    public async Task<IReadOnlyList<RelatedProductItemDto>> SetProductRelationsAsync(
        int productId,
        SetProductRelationsDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var sourceExists = await _unitOfWork.Repository<Product>()
            .AnyAsync(p => p.ProductId == productId && p.IsActive, cancellationToken);
        if (!sourceExists)
            throw new NotFoundException("محصول یافت نشد.", "PRODUCT_NOT_FOUND");

        if (dto.Relations.Any(r => r.RelatedProductId == productId))
            throw new UnprocessableEntityException("محصول نمی‌تواند به خودش مرتبط شود.", "SELF_RELATION_NOT_ALLOWED");

        var deduped = dto.Relations
            .GroupBy(r => (r.RelatedProductId, r.RelationType))
            .Select(g => g.First())
            .ToList();

        var relatedIds = deduped.Select(r => r.RelatedProductId).Distinct().ToList();
        if (relatedIds.Count > 0)
        {
            var existingIds = await _unitOfWork.Repository<Product>()
                .Query()
                .AsNoTracking()
                .Where(p => relatedIds.Contains(p.ProductId) && p.IsActive)
                .Select(p => p.ProductId)
                .ToListAsync(cancellationToken);

            var missing = relatedIds.Except(existingIds).ToList();
            if (missing.Count > 0)
                throw new UnprocessableEntityException(
                    $"محصولات مرتبط با شناسهٔ {string.Join(", ", missing)} یافت نشدند.",
                    "INVALID_PRODUCT_ID");
        }

        var repo = _unitOfWork.Repository<ProductRelation>();
        var existing = await repo.ListAsync(
            new Spec<ProductRelation>().Where(r => r.SourceProductId == productId).AsTracking(),
            cancellationToken);

        foreach (var old in existing)
            repo.Delete(old);

        var order = 1;
        foreach (var item in deduped)
        {
            await repo.AddAsync(new ProductRelation
            {
                SourceProductId = productId,
                RelatedProductId = item.RelatedProductId,
                RelationType = item.RelationType,
                SortOrder = item.SortOrder > 0 ? item.SortOrder : order++
            }, cancellationToken);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return await GetRelatedProductsAsync(productId, null, Math.Max(8, deduped.Count), cancellationToken);
    }

    #endregion

    #region Helpers

    private async Task<List<ProductDto>> LoadProjectedProductsInOrderAsync(
        IReadOnlyList<int> orderedProductIds,
        CancellationToken cancellationToken)
    {
        var items = await _unitOfWork.Repository<Product>()
            .ListAsync(
                new Spec<Product>().Where(p => orderedProductIds.Contains(p.ProductId) && p.IsActive),
                ProductQueryConfig.Projection,
                cancellationToken);

        var byId = items.ToDictionary(p => p.ProductId);
        var ordered = new List<ProductDto>(orderedProductIds.Count);
        foreach (var id in orderedProductIds)
        {
            if (byId.TryGetValue(id, out var dto))
                ordered.Add(dto);
        }

        return ordered;
    }

    private async Task<string> ResolveCollectionSlugAsync(
        string? requestedSlug,
        string title,
        int? excludeId,
        CancellationToken cancellationToken)
    {
        var repo = _unitOfWork.Repository<ProductCollection>();
        if (!string.IsNullOrWhiteSpace(requestedSlug))
        {
            var custom = ProductSlug.FromName(requestedSlug);
            var duplicate = await repo.AnyAsync(
                c => c.Slug == custom && (excludeId == null || c.ProductCollectionId != excludeId.Value),
                cancellationToken);
            if (duplicate)
                throw new ConflictException($"اسلاگ کالکشن «{custom}» تکراری است.", "COLLECTION_SLUG_DUPLICATE");
            return custom;
        }

        var baseSlug = ProductSlug.FromName(title);
        var candidate = baseSlug;
        var suffix = 2;
        while (await repo.AnyAsync(
                   c => c.Slug == candidate && (excludeId == null || c.ProductCollectionId != excludeId.Value),
                   cancellationToken))
        {
            candidate = $"{baseSlug}-{suffix++}";
        }

        return candidate;
    }

    private async Task BumpProductCacheVersionAsync(CancellationToken cancellationToken, int? productId = null)
    {
        if (_cache is null)
            return;

        if (productId.HasValue)
            await _cache.RemoveAsync($"products:{productId.Value}", cancellationToken);

        await _cache.SetAsync("products:version", Guid.NewGuid().ToString("N"), TimeSpan.FromDays(7), cancellationToken);
    }

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ProductCollectionDto MapCollection(ProductCollection c, int productCount) => new()
    {
        ProductCollectionId = c.ProductCollectionId,
        Title = c.Title,
        Slug = c.Slug,
        Description = c.Description,
        BannerImageUrl = c.BannerImageUrl,
        SortOrder = c.SortOrder,
        StartsAtUtc = c.StartsAtUtc,
        EndsAtUtc = c.EndsAtUtc,
        IsActive = c.IsActive,
        ProductCount = productCount
    };

    private static ProductTagDto MapTag(ProductTag t) => new()
    {
        ProductTagId = t.ProductTagId,
        Name = t.Name,
        Slug = t.Slug,
        ColorHex = t.ColorHex,
        IsActive = t.IsActive
    };

    #endregion
}