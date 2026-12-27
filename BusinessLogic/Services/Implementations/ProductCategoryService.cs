using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.Services.Interfaces;
using BusinessLogic.Specifications.ProductCategories;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations;

public sealed class ProductCategoryService : IProductCategoryService
{
    private const string AllCategoriesCacheKey = "categories:all";
    private const string CategoryTreeCacheKey = "categories:tree";
    private const int MaxCategoryDepth = 6;

    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly ICurrentUserService _currentUserService;
    private readonly ILogger<ProductCategoryService> _logger;
    private readonly ICacheService? _cacheService;
    private readonly TimeProvider _timeProvider;

    public ProductCategoryService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ICurrentUserService currentUserService,
        ILogger<ProductCategoryService> logger,
        ICacheService? cacheService = null,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _currentUserService = currentUserService;
        _logger = logger;
        _cacheService = cacheService;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    #region Create

    public async Task<ProductCategoryDto> CreateAsync(CreateProductCategoryDto dto, CancellationToken cancellationToken = default)
    {
        try
        {
            var repo = _unitOfWork.Repository<ProductCategory>();
            var exists = await repo.AnyAsync(pc => pc.CategoryName == dto.Name, cancellationToken);
            if (exists)
                throw new ConflictException("دسته‌بندی با این نام قبلاً وجود دارد.", "CATEGORY_NAME_DUPLICATE");

            ProductCategory? parent = null;
            if (dto.ParentCategoryId.HasValue)
            {
                parent = await repo.GetByIdAsync(dto.ParentCategoryId.Value, cancellationToken);
                if (parent is null || !parent.IsActive)
                    throw new NotFoundException("دسته‌بندی والد یافت نشد.", "PARENT_CATEGORY_NOT_FOUND");

                if (parent.Depth + 1 > MaxCategoryDepth)
                    throw new BusinessException(
                        $"عمق درخت دسته‌بندی نمی‌تواند بیش از {MaxCategoryDepth} سطح باشد.",
                        "CATEGORY_MAX_DEPTH_EXCEEDED");
            }

            var slug = await ResolveSlugForCreateAsync(dto.Slug, dto.Name, cancellationToken);

            var entity = _mapper.Map<ProductCategory>(dto);
            entity.ParentCategoryId = parent?.CategoryId;
            entity.Slug = slug;
            entity.Depth = parent is null ? 0 : parent.Depth + 1;
            entity.MaterializedPath = "/";

            await repo.AddAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            // اکنون CategoryId تولید شده است؛ MaterializedPath نهایی را تنظیم و ذخیره می‌کنیم.
            var parentPath = parent is null ? "/" : EnsureValidPath(parent);
            entity.MaterializedPath = $"{parentPath}{entity.CategoryId}/";
            repo.Update(entity);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            await InvalidateCachesAsync(entity.CategoryId, entity.Slug, null, cancellationToken);

            _logger.LogInformation("Category created by {User} at {Time}. Id={Id}, Name={Name}, ParentId={ParentId}",
                _currentUserService.GetCurrentUserName(), _timeProvider.GetUtcNow().UtcDateTime, entity.CategoryId, entity.CategoryName, entity.ParentCategoryId);

            var result = _mapper.Map<ProductCategoryDto>(entity);
            result.Breadcrumbs = await BuildBreadcrumbsAsync(entity.CategoryId, entity.MaterializedPath, cancellationToken);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while creating category by {User} at {Time}. Input={@Dto}",
                _currentUserService.GetCurrentUserName(), _timeProvider.GetUtcNow().UtcDateTime, dto);
            throw;
        }
    }

    #endregion

    #region Delete

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        try
        {
            var repo = _unitOfWork.Repository<ProductCategory>();
            var entity = await repo.GetByIdAsync(id, cancellationToken);
            if (entity == null || !entity.IsActive)
            {
                _logger.LogWarning("Delete failed. Category with Id={Id} not found or inactive. User={User}, Time={Time}",
                    id, _currentUserService.GetCurrentUserName(), _timeProvider.GetUtcNow().UtcDateTime);
                return false;
            }

            // Phase 17 (Batch 113): بررسی همهٔ وابستگی‌های کلید خارجی (شامل فرزندان/محصولات غیرفعال، منو، کوپن و ویژگی‌ها).
            if (await repo.AnyAsync(c => c.ParentCategoryId == id, cancellationToken))
                throw new ConflictException("این دسته‌بندی دارای دسته‌بندی فرزند است و قابل حذف نیست.", "CATEGORY_HAS_CHILDREN");

            var subcategoryRepo = _unitOfWork.Repository<ProductSubcategory>();
            if (subcategoryRepo != null && await subcategoryRepo.AnyAsync(sc => sc.CategoryId == id, cancellationToken))
                throw new ConflictException("این دسته‌بندی دارای زیردسته‌بندی است و قابل حذف نیست.", "CATEGORY_HAS_SUBCATEGORIES");

            var productRepo = _unitOfWork.Repository<Product>();
            if (productRepo != null && await productRepo.AnyAsync(p => p.CategoryId == id, cancellationToken))
                throw new ConflictException("این دسته‌بندی دارای محصول (فعال یا حذف‌شده) است و قابل حذف نیست.", "CATEGORY_HAS_PRODUCTS");

            var menuRepo = _unitOfWork.Repository<NavigationMenuItem>();
            if (menuRepo is not null && await menuRepo.AnyAsync(m => m.CategoryId == id, cancellationToken))
                throw new ConflictException("این دسته‌بندی در منوی ناوبری فروشگاه استفاده شده و قابل حذف نیست.", "CATEGORY_IN_USE_BY_MENU");

            var couponRepo = _unitOfWork.Repository<Coupon>();
            if (couponRepo is not null && await couponRepo.AnyAsync(c => c.CategoryId == id && c.IsActive, cancellationToken))
                throw new ConflictException("این دسته‌بندی به یک کد تخفیف فعال متصل است و قابل حذف نیست.", "CATEGORY_IN_USE_BY_COUPON");

            var categoryAttrRepo = _unitOfWork.Repository<CategoryAttribute>();
            if (categoryAttrRepo is not null && await categoryAttrRepo.AnyAsync(ca => ca.CategoryId == id, cancellationToken))
                throw new ConflictException("این دسته‌بندی دارای ویژگی‌های اختصاص‌داده‌شده است؛ ابتدا اتصال ویژگی‌ها را حذف کنید.", "CATEGORY_HAS_ATTRIBUTES");

            var slug = entity.Slug;
            repo.Delete(entity);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            await InvalidateCachesAsync(id, slug, null, cancellationToken);

            _logger.LogInformation("Category deleted successfully by {User} at {Time}. Deleted id={Id}",
                _currentUserService.GetCurrentUserName(), _timeProvider.GetUtcNow().UtcDateTime, id);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while deleting category. Id={Id}, User={User}, Time={Time}",
                id, _currentUserService.GetCurrentUserName(), _timeProvider.GetUtcNow().UtcDateTime);
            throw;
        }
    }

    #endregion

    #region Get All & Tree

    public async Task<IEnumerable<ProductCategoryDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        if (_cacheService != null)
        {
            var cached = await _cacheService.GetAsync<List<ProductCategoryDto>>(AllCategoriesCacheKey, cancellationToken);
            if (cached != null)
                return cached;
        }

        try
        {
            var spec = new Spec<ProductCategory>()
                .Where(pc => pc.IsActive)
                .OrderBy(pc => pc.DisplayOrder)
                .ThenBy(pc => pc.CategoryName);

            var categories = await _unitOfWork.Repository<ProductCategory>()
                .ListAsync(spec, ProductCategoryQueryConfig.Projection, cancellationToken);

            var list = categories.ToList();

            if (_cacheService != null)
                await _cacheService.SetAsync(AllCategoriesCacheKey, list, TimeSpan.FromHours(1), cancellationToken);

            _logger.LogInformation("{Count} categories fetched by {User} at {Time}.",
                categories.Count, _currentUserService.GetCurrentUserName(), _timeProvider.GetUtcNow().UtcDateTime);

            return list;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while fetching categories by {User} at {Time}.",
                _currentUserService.GetCurrentUserName(), _timeProvider.GetUtcNow().UtcDateTime);
            throw;
        }
    }

    public async Task<IReadOnlyList<CategoryTreeDto>> GetTreeAsync(CancellationToken cancellationToken = default)
    {
        if (_cacheService != null)
        {
            var cached = await _cacheService.GetAsync<List<CategoryTreeDto>>(CategoryTreeCacheKey, cancellationToken);
            if (cached != null)
                return cached;
        }

        try
        {
            var spec = new Spec<ProductCategory>()
                .Where(pc => pc.IsActive)
                .Include(pc => pc.Subcategories)
                .OrderBy(pc => pc.DisplayOrder)
                .ThenBy(pc => pc.CategoryName);

            var categories = await _unitOfWork.Repository<ProductCategory>()
                .ListAsync(spec, cancellationToken);

            var nodesById = categories.ToDictionary(
                c => c.CategoryId,
                c => new CategoryTreeDto
                {
                    CategoryId = c.CategoryId,
                    ParentCategoryId = c.ParentCategoryId,
                    Name = c.CategoryName,
                    Slug = c.Slug,
                    Depth = c.Depth,
                    DisplayOrder = c.DisplayOrder,
                    ImageUrl = c.ImageUrl,
                    IconUrl = c.IconUrl,
                    IsActive = c.IsActive,
                    Subcategories = c.Subcategories
                        .Where(s => s.IsActive)
                        .OrderBy(s => s.SubcategoryName)
                        .Select(s => new ProductSubcategoryDto
                        {
                            SubcategoryId = s.SubcategoryId,
                            SubcategoryName = s.SubcategoryName,
                            CategoryId = s.CategoryId,
                            CategoryName = c.CategoryName,
                            IsActive = s.IsActive,
                            Description = s.Description
                        })
                        .ToList()
                });

            var roots = new List<CategoryTreeDto>();
            foreach (var c in categories)
            {
                var node = nodesById[c.CategoryId];
                if (c.ParentCategoryId.HasValue && nodesById.TryGetValue(c.ParentCategoryId.Value, out var parentNode))
                    parentNode.Children.Add(node);
                else
                    roots.Add(node);
            }

            SortTreeRecursively(roots);

            if (_cacheService != null)
                await _cacheService.SetAsync(CategoryTreeCacheKey, roots, TimeSpan.FromHours(1), cancellationToken);

            return roots;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while fetching category tree by {User} at {Time}.",
                _currentUserService.GetCurrentUserName(), _timeProvider.GetUtcNow().UtcDateTime);
            throw;
        }
    }

    #endregion

    #region Get By Id & Slug

    public async Task<ProductCategoryDto?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var cacheKey = $"categories:{id}";
        if (_cacheService != null)
        {
            var cached = await _cacheService.GetAsync<ProductCategoryDto>(cacheKey, cancellationToken);
            if (cached != null)
                return cached;
        }

        try
        {
            var spec = new Spec<ProductCategory>()
                .Where(pc => pc.CategoryId == id)
                .Where(pc => pc.IsActive);

            var dto = await _unitOfWork.Repository<ProductCategory>()
                .FirstOrDefaultAsync(spec, ProductCategoryQueryConfig.Projection, cancellationToken);

            if (dto == null)
            {
                _logger.LogWarning("Category with Id={Id} not found. Requested by {User} at {Time}.",
                    id, _currentUserService.GetCurrentUserName(), _timeProvider.GetUtcNow().UtcDateTime);
                return null;
            }

            dto.Breadcrumbs = await BuildBreadcrumbsAsync(dto.ProductCategoryId, dto.MaterializedPath, cancellationToken);

            if (_cacheService != null)
                await _cacheService.SetAsync(cacheKey, dto, TimeSpan.FromHours(1), cancellationToken);

            _logger.LogInformation("Category fetched by {User} at {Time}. Id={Id}",
                _currentUserService.GetCurrentUserName(), _timeProvider.GetUtcNow().UtcDateTime, id);

            return dto;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while fetching category Id={Id} by {User} at {Time}",
                id, _currentUserService.GetCurrentUserName(), _timeProvider.GetUtcNow().UtcDateTime);
            throw;
        }
    }

    public async Task<ProductCategoryDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(slug))
            return null;

        var normalized = slug.Trim();
        var cacheKey = $"categories:slug:{normalized}";
        if (_cacheService != null)
        {
            var cached = await _cacheService.GetAsync<ProductCategoryDto>(cacheKey, cancellationToken);
            if (cached != null)
                return cached;
        }

        var spec = new Spec<ProductCategory>()
            .Where(pc => pc.Slug == normalized && pc.IsActive);

        var dto = await _unitOfWork.Repository<ProductCategory>()
            .FirstOrDefaultAsync(spec, ProductCategoryQueryConfig.Projection, cancellationToken);

        if (dto is null)
            return null;

        dto.Breadcrumbs = await BuildBreadcrumbsAsync(dto.ProductCategoryId, dto.MaterializedPath, cancellationToken);

        if (_cacheService != null)
            await _cacheService.SetAsync(cacheKey, dto, TimeSpan.FromHours(1), cancellationToken);

        return dto;
    }

    #endregion

    #region Update

    public async Task<ProductCategoryDto?> UpdateAsync(UpdateProductCategoryDto dto, CancellationToken cancellationToken = default)
    {
        try
        {
            var repo = _unitOfWork.Repository<ProductCategory>();
            var exists = await repo.AnyAsync(pc => pc.CategoryName == dto.Name && pc.CategoryId != dto.ProductCategoryId, cancellationToken);
            if (exists)
                throw new ConflictException("دسته‌بندی با این نام قبلاً وجود دارد.", "CATEGORY_NAME_DUPLICATE");

            var entity = await repo.GetByIdAsync(dto.ProductCategoryId, cancellationToken);
            if (entity == null || !entity.IsActive)
            {
                _logger.LogWarning("Update failed. Category with Id={Id} not found or inactive.", dto.ProductCategoryId);
                return null;
            }

            if (dto.ClearParent && dto.ParentCategoryId.HasValue)
                throw new UnprocessableEntityException("ارسال هم‌زمان ClearParent و ParentCategoryId مجاز نیست.", "INVALID_PARENT_CATEGORY");

            var oldSlug = entity.Slug;
            var oldPath = EnsureValidPath(entity);
            var oldDepth = entity.Depth;
            var reparentRequested = dto.ClearParent || dto.ParentCategoryId.HasValue;

            ProductCategory? newParent = null;
            if (reparentRequested && !dto.ClearParent && dto.ParentCategoryId.HasValue)
            {
                var targetParentId = dto.ParentCategoryId.Value;
                if (targetParentId == entity.CategoryId)
                    throw new BusinessException("دسته‌بندی نمی‌تواند والد خودش باشد.", "CATEGORY_CYCLE_DETECTED");

                newParent = await repo.GetByIdAsync(targetParentId, cancellationToken);
                if (newParent is null || !newParent.IsActive)
                    throw new NotFoundException("دسته‌بندی والد یافت نشد.", "PARENT_CATEGORY_NOT_FOUND");

                var targetPath = EnsureValidPath(newParent);
                if (targetPath.StartsWith(oldPath, StringComparison.Ordinal) || await IsDescendantByParentLinksAsync(entity.CategoryId, targetParentId, cancellationToken))
                    throw new BusinessException("انتقال دسته‌بندی به یکی از زیرمجموعه‌های خودش مجاز نیست.", "CATEGORY_CYCLE_DETECTED");
            }

            if (!string.IsNullOrWhiteSpace(dto.Slug))
            {
                var normalizedSlug = ProductSlug.FromName(dto.Slug);
                var slugTaken = await repo.AnyAsync(
                    pc => pc.Slug == normalizedSlug && pc.CategoryId != entity.CategoryId,
                    cancellationToken);
                if (slugTaken)
                    throw new ConflictException("شناسهٔ سئو (Slug) دسته‌بندی تکراری است.", "CATEGORY_SLUG_DUPLICATE");

                entity.Slug = normalizedSlug;
            }

            _mapper.Map(dto, entity);

            if (reparentRequested)
            {
                var newParentPath = newParent is null ? "/" : EnsureValidPath(newParent);
                var newPath = $"{newParentPath}{entity.CategoryId}/";
                var newDepth = newParent is null ? 0 : newParent.Depth + 1;

                var descendants = await repo.ListAsync(
                    new Spec<ProductCategory>()
                        .Where(c => c.CategoryId != entity.CategoryId && c.MaterializedPath.StartsWith(oldPath))
                        .AsTracking(),
                    cancellationToken);

                var maxSubtreeDepth = descendants.Count > 0
                    ? descendants.Max(d => d.Depth - oldDepth)
                    : 0;
                if (newDepth + maxSubtreeDepth > MaxCategoryDepth)
                    throw new BusinessException(
                        $"عمق درخت دسته‌بندی نمی‌تواند بیش از {MaxCategoryDepth} سطح باشد.",
                        "CATEGORY_MAX_DEPTH_EXCEEDED");

                entity.ParentCategoryId = newParent?.CategoryId;
                entity.MaterializedPath = newPath;
                entity.Depth = newDepth;

                var depthDelta = newDepth - oldDepth;
                foreach (var desc in descendants)
                {
                    desc.MaterializedPath = newPath + desc.MaterializedPath[oldPath.Length..];
                    desc.Depth += depthDelta;
                    repo.Update(desc);
                }
            }

            repo.Update(entity);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            await InvalidateCachesAsync(entity.CategoryId, oldSlug, entity.Slug, cancellationToken);

            var updatedDto = _mapper.Map<ProductCategoryDto>(entity);
            updatedDto.Breadcrumbs = await BuildBreadcrumbsAsync(entity.CategoryId, entity.MaterializedPath, cancellationToken);
            _logger.LogInformation("Category updated by {User} at {Time}. Id={Id}",
                _currentUserService.GetCurrentUserName(), _timeProvider.GetUtcNow().UtcDateTime, entity.CategoryId);
            return updatedDto;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error while updating category by {User}. Input={@Dto}", _currentUserService.GetCurrentUserName(), dto);
            throw;
        }
    }

    #endregion

    #region Helpers

    private async Task<string> ResolveSlugForCreateAsync(string? requestedSlug, string name, CancellationToken cancellationToken)
    {
        var repo = _unitOfWork.Repository<ProductCategory>();
        if (!string.IsNullOrWhiteSpace(requestedSlug))
        {
            var custom = ProductSlug.FromName(requestedSlug);
            if (await repo.AnyAsync(c => c.Slug == custom, cancellationToken))
                throw new ConflictException("شناسهٔ سئو (Slug) دسته‌بندی تکراری است.", "CATEGORY_SLUG_DUPLICATE");
            return custom;
        }

        var baseSlug = ProductSlug.FromName(name);
        var candidate = baseSlug;
        var suffix = 2;
        while (await repo.AnyAsync(c => c.Slug == candidate, cancellationToken))
        {
            var suffixText = $"-{suffix++}";
            var trimmed = baseSlug.Length + suffixText.Length > 150
                ? baseSlug[..Math.Max(1, 150 - suffixText.Length)]
                : baseSlug;
            candidate = trimmed.Trim('-') + suffixText;
        }

        return candidate;
    }

    private async Task<bool> IsDescendantByParentLinksAsync(int ancestorId, int candidateId, CancellationToken cancellationToken)
    {
        var repo = _unitOfWork.Repository<ProductCategory>();
        var visited = new HashSet<int> { ancestorId };
        int? currentId = candidateId;
        var guard = 0;

        while (currentId.HasValue && guard++ < 32)
        {
            if (currentId.Value == ancestorId)
                return true;
            if (!visited.Add(currentId.Value))
                return false;

            var node = await repo.GetByIdAsync(currentId.Value, cancellationToken);
            currentId = node?.ParentCategoryId;
        }

        return false;
    }

    private async Task<List<CategoryBreadcrumbDto>> BuildBreadcrumbsAsync(
        int categoryId,
        string? materializedPath,
        CancellationToken cancellationToken)
    {
        var ids = ParsePathIds(materializedPath);
        if (ids.Count == 0)
            ids.Add(categoryId);

        var nodes = await _unitOfWork.Repository<ProductCategory>()
            .ListAsync(
                new Spec<ProductCategory>().Where(c => ids.Contains(c.CategoryId)),
                cancellationToken);

        var byId = nodes.ToDictionary(n => n.CategoryId);
        var result = new List<CategoryBreadcrumbDto>(ids.Count);
        foreach (var id in ids)
        {
            if (byId.TryGetValue(id, out var c))
            {
                result.Add(new CategoryBreadcrumbDto
                {
                    CategoryId = c.CategoryId,
                    Name = c.CategoryName,
                    Slug = c.Slug,
                    Depth = c.Depth
                });
            }
        }

        return result;
    }

    private static List<int> ParsePathIds(string? materializedPath)
    {
        if (string.IsNullOrWhiteSpace(materializedPath))
            return new List<int>();

        var ids = new List<int>();
        foreach (var part in materializedPath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(part, out var id))
                ids.Add(id);
        }

        return ids;
    }

    private static string EnsureValidPath(ProductCategory category)
    {
        if (!string.IsNullOrWhiteSpace(category.MaterializedPath) && category.MaterializedPath.Length > 1)
            return category.MaterializedPath;

        return $"/{category.CategoryId}/";
    }

    private static void SortTreeRecursively(List<CategoryTreeDto> nodes)
    {
        nodes.Sort((a, b) =>
        {
            var cmp = a.DisplayOrder.CompareTo(b.DisplayOrder);
            return cmp != 0 ? cmp : string.Compare(a.Name, b.Name, StringComparison.Ordinal);
        });

        foreach (var node in nodes)
        {
            if (node.Children.Count > 0)
                SortTreeRecursively(node.Children);
        }
    }

    private async Task InvalidateCachesAsync(int categoryId, string? slugA, string? slugB, CancellationToken cancellationToken)
    {
        if (_cacheService is null)
            return;

        await _cacheService.RemoveAsync(AllCategoriesCacheKey, cancellationToken);
        await _cacheService.RemoveAsync(CategoryTreeCacheKey, cancellationToken);
        await _cacheService.RemoveAsync($"categories:{categoryId}", cancellationToken);

        if (!string.IsNullOrWhiteSpace(slugA))
            await _cacheService.RemoveAsync($"categories:slug:{slugA}", cancellationToken);
        if (!string.IsNullOrWhiteSpace(slugB) && !string.Equals(slugA, slugB, StringComparison.Ordinal))
            await _cacheService.RemoveAsync($"categories:slug:{slugB}", cancellationToken);

        await _cacheService.SetAsync("products:version", Guid.NewGuid().ToString("N"), TimeSpan.FromDays(7), cancellationToken);
    }

    #endregion
}