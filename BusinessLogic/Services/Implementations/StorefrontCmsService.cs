using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Storefront;
using BusinessLogic.Services.Interfaces;

namespace BusinessLogic.Services.Implementations;

/// <summary>Phase 16 (Batch 98) — پیاده‌سازی CMS سبک ویترین فروشگاه با کش و زمان‌بندی مبتنی بر TimeProvider.</summary>
public sealed class StorefrontCmsService : IStorefrontCmsService
{
    private const string MenusCachePrefix = "storefront:menus:";
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICacheService? _cache;
    private readonly TimeProvider _timeProvider;

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public StorefrontCmsService(
        IUnitOfWork unitOfWork,
        ICacheService? cache = null,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _cache = cache;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    #region Banners

    public async Task<IReadOnlyList<StoreBannerDto>> GetPublicBannersAsync(
        BannerPlacement? placement = null,
        CancellationToken cancellationToken = default)
    {
        var now = UtcNow;
        var spec = new Spec<StoreBanner>()
            .Where(b => b.IsActive
                        && (b.StartsAtUtc == null || b.StartsAtUtc <= now)
                        && (b.EndsAtUtc == null || b.EndsAtUtc >= now))
            .OrderBy(b => b.SortOrder)
            .ThenBy(b => b.StoreBannerId);

        if (placement.HasValue)
            spec.Where(b => b.Placement == placement.Value);

        var list = await _unitOfWork.Repository<StoreBanner>().ListAsync(spec, cancellationToken);
        return list.Select(MapBanner).ToList();
    }

    public async Task<IReadOnlyList<StoreBannerDto>> GetAllBannersAsync(CancellationToken cancellationToken = default)
    {
        var list = await _unitOfWork.Repository<StoreBanner>().ListAsync(
            new Spec<StoreBanner>().OrderBy(b => b.Placement).ThenBy(b => b.SortOrder).ThenBy(b => b.StoreBannerId),
            cancellationToken);
        return list.Select(MapBanner).ToList();
    }

    public async Task<StoreBannerDto> CreateBannerAsync(UpsertStoreBannerDto dto, CancellationToken cancellationToken = default)
    {
        var entity = new StoreBanner
        {
            Placement = dto.Placement,
            Title = dto.Title.Trim(),
            Subtitle = NormalizeOptional(dto.Subtitle),
            ImageUrl = dto.ImageUrl.Trim(),
            MobileImageUrl = NormalizeOptional(dto.MobileImageUrl),
            LinkUrl = NormalizeOptional(dto.LinkUrl),
            SortOrder = dto.SortOrder,
            StartsAtUtc = dto.StartsAtUtc,
            EndsAtUtc = dto.EndsAtUtc,
            IsActive = dto.IsActive
        };

        await _unitOfWork.Repository<StoreBanner>().AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return MapBanner(entity);
    }

    public async Task<StoreBannerDto?> UpdateBannerAsync(int id, UpsertStoreBannerDto dto, CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<StoreBanner>();
        var entity = await repo.GetByIdAsync(id, cancellationToken);
        if (entity is null)
            return null;

        entity.Placement = dto.Placement;
        entity.Title = dto.Title.Trim();
        entity.Subtitle = NormalizeOptional(dto.Subtitle);
        entity.ImageUrl = dto.ImageUrl.Trim();
        entity.MobileImageUrl = NormalizeOptional(dto.MobileImageUrl);
        entity.LinkUrl = NormalizeOptional(dto.LinkUrl);
        entity.SortOrder = dto.SortOrder;
        entity.StartsAtUtc = dto.StartsAtUtc;
        entity.EndsAtUtc = dto.EndsAtUtc;
        entity.IsActive = dto.IsActive;

        repo.Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return MapBanner(entity);
    }

    public async Task<bool> DeleteBannerAsync(int id, CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<StoreBanner>();
        var entity = await repo.GetByIdAsync(id, cancellationToken);
        if (entity is null)
            return false;

        repo.Delete(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    #endregion

    #region Static Pages

    public async Task<IReadOnlyList<StaticPageDto>> GetPublishedPagesAsync(CancellationToken cancellationToken = default)
    {
        var list = await _unitOfWork.Repository<StaticPage>().ListAsync(
            new Spec<StaticPage>().Where(p => p.IsPublished).OrderBy(p => p.Title),
            cancellationToken);
        return list.Select(MapPage).ToList();
    }

    public async Task<StaticPageDto?> GetPublishedPageBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(slug))
            return null;

        var normalized = slug.Trim().ToLowerInvariant();
        var page = await _unitOfWork.Repository<StaticPage>().FirstOrDefaultAsync(
            new Spec<StaticPage>().Where(p => p.Slug == normalized && p.IsPublished),
            cancellationToken);
        return page is null ? null : MapPage(page);
    }

    public async Task<IReadOnlyList<StaticPageDto>> GetAllPagesAsync(CancellationToken cancellationToken = default)
    {
        var list = await _unitOfWork.Repository<StaticPage>().ListAsync(
            new Spec<StaticPage>().OrderBy(p => p.Slug),
            cancellationToken);
        return list.Select(MapPage).ToList();
    }

    public async Task<StaticPageDto> CreatePageAsync(UpsertStaticPageDto dto, CancellationToken cancellationToken = default)
    {
        var slug = ProductSlug.FromName(dto.Slug);
        var repo = _unitOfWork.Repository<StaticPage>();
        if (await repo.AnyAsync(p => p.Slug == slug, cancellationToken))
            throw new ConflictException($"صفحه‌ای با شناسهٔ «{slug}» از قبل وجود دارد.", "STATIC_PAGE_SLUG_DUPLICATE");

        var entity = new StaticPage
        {
            Slug = slug,
            Title = dto.Title.Trim(),
            ContentHtml = dto.ContentHtml,
            MetaTitle = NormalizeOptional(dto.MetaTitle),
            MetaDescription = NormalizeOptional(dto.MetaDescription),
            IsPublished = dto.IsPublished,
            UpdatedAtUtc = UtcNow
        };

        await repo.AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return MapPage(entity);
    }

    public async Task<StaticPageDto?> UpdatePageAsync(int id, UpsertStaticPageDto dto, CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<StaticPage>();
        var entity = await repo.GetByIdAsync(id, cancellationToken);
        if (entity is null)
            return null;

        var slug = ProductSlug.FromName(dto.Slug);
        if (await repo.AnyAsync(p => p.Slug == slug && p.StaticPageId != id, cancellationToken))
            throw new ConflictException($"صفحه‌ای با شناسهٔ «{slug}» از قبل وجود دارد.", "STATIC_PAGE_SLUG_DUPLICATE");

        entity.Slug = slug;
        entity.Title = dto.Title.Trim();
        entity.ContentHtml = dto.ContentHtml;
        entity.MetaTitle = NormalizeOptional(dto.MetaTitle);
        entity.MetaDescription = NormalizeOptional(dto.MetaDescription);
        entity.IsPublished = dto.IsPublished;
        entity.UpdatedAtUtc = UtcNow;

        repo.Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return MapPage(entity);
    }

    public async Task<bool> DeletePageAsync(int id, CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<StaticPage>();
        var entity = await repo.GetByIdAsync(id, cancellationToken);
        if (entity is null)
            return false;

        repo.Delete(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }

    #endregion

    #region Navigation Menus

    public async Task<IReadOnlyList<NavigationMenuItemDto>> GetPublicMenusAsync(
        MenuLocation? location = null,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = $"{MenusCachePrefix}{(location?.ToString() ?? "all")}";
        if (_cache is not null)
        {
            var cached = await _cache.GetAsync<List<NavigationMenuItemDto>>(cacheKey, cancellationToken);
            if (cached is not null)
                return cached;
        }

        var spec = new Spec<NavigationMenuItem>()
            .Where(m => m.IsActive)
            .Include(m => m.Category)
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.NavigationMenuItemId);

        if (location.HasValue)
            spec.Where(m => m.MenuLocation == location.Value);

        var items = await _unitOfWork.Repository<NavigationMenuItem>().ListAsync(spec, cancellationToken);
        var byId = items.ToDictionary(
            m => m.NavigationMenuItemId,
            m => new NavigationMenuItemDto
            {
                NavigationMenuItemId = m.NavigationMenuItemId,
                MenuLocation = m.MenuLocation,
                ParentId = m.ParentId,
                Label = m.Label,
                Url = m.Url,
                CategoryId = m.CategoryId,
                CategorySlug = m.Category?.Slug,
                SortOrder = m.SortOrder,
                IsActive = m.IsActive
            });

        var roots = new List<NavigationMenuItemDto>();
        foreach (var item in items)
        {
            var dto = byId[item.NavigationMenuItemId];
            if (item.ParentId.HasValue && byId.TryGetValue(item.ParentId.Value, out var parent))
                parent.Children.Add(dto);
            else
                roots.Add(dto);
        }

        if (_cache is not null)
            await _cache.SetAsync(cacheKey, roots, TimeSpan.FromMinutes(10), cancellationToken);

        return roots;
    }

    public async Task<NavigationMenuItemDto> CreateMenuItemAsync(
        UpsertNavigationMenuItemDto dto,
        CancellationToken cancellationToken = default)
    {
        if (dto.ParentId.HasValue)
        {
            var parentExists = await _unitOfWork.Repository<NavigationMenuItem>()
                .AnyAsync(m => m.NavigationMenuItemId == dto.ParentId.Value, cancellationToken);
            if (!parentExists)
                throw new NotFoundException("آیتم والد منو یافت نشد.", "MENU_PARENT_NOT_FOUND");
        }

        string? categorySlug = null;
        if (dto.CategoryId.HasValue)
        {
            var cat = await _unitOfWork.Repository<ProductCategory>().GetByIdAsync(dto.CategoryId.Value, cancellationToken)
                ?? throw new NotFoundException("دسته‌بندی یافت نشد.", "CATEGORY_NOT_FOUND");
            categorySlug = cat.Slug;
        }

        var entity = new NavigationMenuItem
        {
            MenuLocation = dto.MenuLocation,
            ParentId = dto.ParentId,
            Label = dto.Label.Trim(),
            Url = NormalizeOptional(dto.Url),
            CategoryId = dto.CategoryId,
            SortOrder = dto.SortOrder,
            IsActive = dto.IsActive
        };

        await _unitOfWork.Repository<NavigationMenuItem>().AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await InvalidateMenuCachesAsync(cancellationToken);

        return new NavigationMenuItemDto
        {
            NavigationMenuItemId = entity.NavigationMenuItemId,
            MenuLocation = entity.MenuLocation,
            ParentId = entity.ParentId,
            Label = entity.Label,
            Url = entity.Url,
            CategoryId = entity.CategoryId,
            CategorySlug = categorySlug,
            SortOrder = entity.SortOrder,
            IsActive = entity.IsActive
        };
    }

    public async Task<NavigationMenuItemDto?> UpdateMenuItemAsync(
        int id,
        UpsertNavigationMenuItemDto dto,
        CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<NavigationMenuItem>();
        var entity = await repo.GetByIdAsync(id, cancellationToken);
        if (entity is null)
            return null;

        if (dto.ParentId == id)
            throw new BusinessException("آیتم منو نمی‌تواند والد خودش باشد.", "MENU_CYCLE_DETECTED");

        // Phase 17 (Batch 115): بررسی وجود والد و جلوگیری از چرخهٔ غیرمستقیم (A -> B -> A).
        if (dto.ParentId.HasValue)
        {
            var visited = new HashSet<int> { id };
            var cursorId = dto.ParentId;
            while (cursorId.HasValue)
            {
                if (!visited.Add(cursorId.Value))
                    throw new BusinessException("انتخاب این والد باعث ایجاد حلقه در درخت منو می‌شود.", "MENU_CYCLE_DETECTED");

                var cursor = await repo.GetByIdAsync(cursorId.Value, cancellationToken);
                if (cursor is null)
                {
                    if (cursorId == dto.ParentId)
                        throw new NotFoundException("آیتم والد منو یافت نشد.", "MENU_PARENT_NOT_FOUND");
                    break;
                }

                cursorId = cursor.ParentId;
            }
        }

        string? categorySlug = null;
        if (dto.CategoryId.HasValue)
        {
            var cat = await _unitOfWork.Repository<ProductCategory>().GetByIdAsync(dto.CategoryId.Value, cancellationToken)
                ?? throw new NotFoundException("دسته‌بندی یافت نشد.", "CATEGORY_NOT_FOUND");
            categorySlug = cat.Slug;
        }

        entity.MenuLocation = dto.MenuLocation;
        entity.ParentId = dto.ParentId;
        entity.Label = dto.Label.Trim();
        entity.Url = NormalizeOptional(dto.Url);
        entity.CategoryId = dto.CategoryId;
        entity.SortOrder = dto.SortOrder;
        entity.IsActive = dto.IsActive;

        repo.Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await InvalidateMenuCachesAsync(cancellationToken);

        return new NavigationMenuItemDto
        {
            NavigationMenuItemId = entity.NavigationMenuItemId,
            MenuLocation = entity.MenuLocation,
            ParentId = entity.ParentId,
            Label = entity.Label,
            Url = entity.Url,
            CategoryId = entity.CategoryId,
            CategorySlug = categorySlug,
            SortOrder = entity.SortOrder,
            IsActive = entity.IsActive
        };
    }

    public async Task<bool> DeleteMenuItemAsync(int id, CancellationToken cancellationToken = default)
    {
        var repo = _unitOfWork.Repository<NavigationMenuItem>();
        var entity = await repo.GetByIdAsync(id, cancellationToken);
        if (entity is null)
            return false;

        if (await repo.AnyAsync(m => m.ParentId == id, cancellationToken))
            throw new ConflictException("این آیتم منو دارای زیرمنو است و قابل حذف نیست.", "MENU_HAS_CHILDREN");

        repo.Delete(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await InvalidateMenuCachesAsync(cancellationToken);
        return true;
    }

    #endregion

    private async Task InvalidateMenuCachesAsync(CancellationToken cancellationToken)
    {
        if (_cache is null)
            return;

        await _cache.RemoveAsync($"{MenusCachePrefix}all", cancellationToken);
        foreach (var loc in Enum.GetValues<MenuLocation>())
            await _cache.RemoveAsync($"{MenusCachePrefix}{loc}", cancellationToken);
    }

    private static string? NormalizeOptional(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static StoreBannerDto MapBanner(StoreBanner b) => new()
    {
        StoreBannerId = b.StoreBannerId,
        Placement = b.Placement,
        Title = b.Title,
        Subtitle = b.Subtitle,
        ImageUrl = b.ImageUrl,
        MobileImageUrl = b.MobileImageUrl,
        LinkUrl = b.LinkUrl,
        SortOrder = b.SortOrder,
        StartsAtUtc = b.StartsAtUtc,
        EndsAtUtc = b.EndsAtUtc,
        IsActive = b.IsActive
    };

    private static StaticPageDto MapPage(StaticPage p) => new()
    {
        StaticPageId = p.StaticPageId,
        Slug = p.Slug,
        Title = p.Title,
        ContentHtml = p.ContentHtml,
        MetaTitle = p.MetaTitle,
        MetaDescription = p.MetaDescription,
        IsPublished = p.IsPublished,
        UpdatedAtUtc = p.UpdatedAtUtc
    };
}