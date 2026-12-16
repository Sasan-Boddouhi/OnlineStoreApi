using Application.Common.Helpers;
using Application.Common.Queries;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using BusinessLogic.Specifications.Products;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Linq.Expressions;

namespace BusinessLogic.Services.Implementations;

public sealed class ProductService : IProductService
{
    private static readonly ActivitySource ActivitySource = new("OnlineStore.Services");

    /// <summary>Phase 7 (R26): نام واریانتی که همراه هر محصول جدید ساخته می‌شود.</summary>
    private const string DefaultVariantName = "Default";

    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly ICurrentUserService _currentUserService;
    private readonly ILogger<ProductService> _logger;
    private readonly IAuditService _auditService;
    private readonly ICacheService? _cacheService;

    public ProductService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ICurrentUserService currentUserService,
        IAuditService auditService,
        ILogger<ProductService> logger,
        ICacheService? cacheService = null)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _currentUserService = currentUserService;
        _auditService = auditService;
        _logger = logger;
        _cacheService = cacheService;
    }

    #region Query

    public Task<PagedResult<ProductDto>> GetByQueryAsync(
        QueryContract<Product> query,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
        => GetByQueryAsync(query, ProductListCriteria.None, includeInactive, cancellationToken);

    public async Task<PagedResult<ProductDto>> GetByQueryAsync(
        QueryContract<Product> query,
        ProductListCriteria criteria,
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        using var activity = ActivitySource.StartActivity("Product.GetByQuery", ActivityKind.Internal);

        // Batch 60 (API-10) / Phase 16 (Batch 95): شرط‌های نوع‌دار پیش از ساخت کلید کش در خود query ادغام می‌شوند.
        // در صورت فیلتر روی categoryId، همهٔ دسته‌های زیرشاخه (درخت چندسطحی) نیز در بر گرفته می‌شوند.
        IReadOnlyCollection<int>? expandedCategoryIds = criteria.CategoryId.HasValue
            ? await ResolveDescendantCategoryIdsAsync(criteria.CategoryId.Value, cancellationToken)
            : null;

        query = ApplyCriteria(query, criteria, expandedCategoryIds);

        // Batch 6 (F-15): فهرست با و بدون محصولات غیرفعال کلید کش جدا دارد؛
        // وگرنه پاسخ مدیر کاتالوگ (شامل حذف‌شده‌ها) به کاربر عمومی برمی‌گشت.
        var version = _cacheService != null ? await _cacheService.GetAsync<string>("products:version", cancellationToken) ?? "v1" : "v1";
        var cacheKey = $"{query.ToCacheKey(includeInactive ? "products:all" : "products")}:{version}";
        if (_cacheService != null)
        {
            var cached = await _cacheService.GetAsync<PagedResult<ProductDto>>(cacheKey, cancellationToken);
            if (cached != null)
            {
                activity?.SetTag("cache.hit", true);
                return cached;
            }
        }

        try
        {
            var spec = query.ToSpec();

            // Batch 6 (F-15): محصول حذف‌شده (IsActive = false) در فهرست عمومی دیده نمی‌شود،
            // همان قاعده‌ای که GetByIdAsync از قبل داشت.
            if (!includeInactive)
                spec.Where(p => p.IsActive);

            var items = await _unitOfWork.Repository<Product>()
                .ListAsync(spec, ProductQueryConfig.Projection, cancellationToken);

            var totalCount = await _unitOfWork.Repository<Product>()
                .CountAsync(spec, cancellationToken);

            int pageNumber, pageSize;
            if (query.Skip.HasValue || query.Take.HasValue)
            {
                pageSize = query.Take ?? 20;
                var skip = query.Skip ?? 0;
                pageNumber = skip / pageSize + 1;
            }
            else
            {
                pageNumber = query.Page ?? 1;
                pageSize = query.Size ?? 20;
            }

            activity?.SetTag("products.count", totalCount);
            activity?.SetTag("page.number", pageNumber);
            activity?.SetTag("page.size", pageSize);
            activity?.SetStatus(ActivityStatusCode.Ok);

            await HydrateCategoryPathsAsync(items, cancellationToken);

            var result = new PagedResult<ProductDto>
            {
                Items = items,
                TotalCount = totalCount,
                PageNumber = pageNumber,
                PageSize = pageSize
            };

            if (_cacheService != null)
            {
                await _cacheService.SetAsync(cacheKey, result, TimeSpan.FromMinutes(5), cancellationToken);
            }

            return result;
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
    }

    public async Task<ProductDto?> GetByIdAsync(
        int id,
        CancellationToken cancellationToken = default)
    {
        using var activity = ActivitySource.StartActivity("Product.GetById", ActivityKind.Internal);
        activity?.SetTag("product.id", id);

        var cacheKey = $"products:{id}";
        if (_cacheService != null)
        {
            var cached = await _cacheService.GetAsync<ProductDto>(cacheKey, cancellationToken);
            if (cached != null)
            {
                activity?.SetTag("cache.hit", true);
                return cached;
            }
        }

        try
        {
            var spec = new Spec<Product>().Where(p => p.ProductId == id).Where(p => p.IsActive);

            var result = await _unitOfWork.Repository<Product>()
                .FirstOrDefaultAsync(spec, ProductQueryConfig.Projection, cancellationToken);

            if (result != null)
                await HydrateCategoryPathsAsync(new[] { result }, cancellationToken);

            activity?.SetTag("product.found", result != null);
            activity?.SetStatus(ActivityStatusCode.Ok);

            if (_cacheService != null && result != null)
            {
                await _cacheService.SetAsync(cacheKey, result, TimeSpan.FromMinutes(5), cancellationToken);
            }

            return result;
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
    }

    // ---------------- Batch 60 (API-10): پارامترهای نوع‌دار فهرست ----------------

    /// <summary>
    /// شرط‌های نوع‌دار را با AND به فیلتر زبان کوچک اضافه می‌کند و مرتب‌سازی آماده را (اگر باشد)
    /// جایگزین مرتب‌سازی زبان کوچک می‌کند. صفحه‌بندی دست نمی‌خورد.
    /// </summary>
    private static QueryContract<Product> ApplyCriteria(
        QueryContract<Product> query,
        ProductListCriteria criteria,
        IReadOnlyCollection<int>? expandedCategoryIds = null)
    {
        var filter = query.Filter;

        void AddCondition(Expression<Func<Product, bool>> condition)
            => filter = filter is null ? condition : CombineAnd(filter, condition);

        var q = criteria.Q?.Trim();
        if (!string.IsNullOrEmpty(q))
            AddCondition(Bind<string>((p, s) => p.Name.Contains(s) || (p.Description != null && p.Description.Contains(s)), q));

        if (criteria.CategoryId is int categoryId)
        {
            if (expandedCategoryIds is { Count: > 1 })
            {
                var ids = expandedCategoryIds.OrderBy(i => i).ToArray();
                AddCondition(Bind<int[]>(
                    (p, set) => (p.CategoryId.HasValue && set.Contains(p.CategoryId.Value)) || set.Contains(p.Subcategory.CategoryId),
                    ids));
            }
            else
            {
                AddCondition(Bind<int>(
                    (p, id) => p.CategoryId == id || p.Subcategory.CategoryId == id,
                    categoryId));
            }
        }

        if (criteria.SubcategoryId is int subcategoryId)
            AddCondition(Bind<int>((p, id) => p.SubcategoryId == id, subcategoryId));

        if (criteria.BrandId is int brandId)
            AddCondition(Bind<int?>((p, id) => p.BrandId == id, brandId));

        if (criteria.InStock is bool inStock)
            AddCondition(inStock ? InStock : Negate(InStock));

        var sorts = criteria.Sort is ProductListSort preset ? PresetSorts(preset) : query.Sorts;

        return new QueryContract<Product>
        {
            Filter = filter,
            Sorts = sorts,
            Page = query.Page,
            Size = query.Size,
            Skip = query.Skip,
            Take = query.Take
        };
    }

    /// <summary>
    /// محصولی که دست‌کم یک پیشنهاد قابل خرید دارد: واریانت فعال، پیشنهاد فعال، فروشندهٔ تأییدشده و فعال،
    /// و موجودی فعال بیشتر از صفر (همان قاعدهٔ پیشنهادهای نمایش‌داده‌شده در <see cref="ProductQueryConfig.Projection"/>).
    /// </summary>
    private static readonly Expression<Func<Product, bool>> InStock =
        p => p.Variants.Any(v => v.IsActive && v.Listings.Any(l =>
            l.Status == SellerProductStatus.Active
            && l.Seller != null
            && l.Seller.Status == SellerStatus.Approved
            && l.Seller.IsActive
            && l.Inventories.Any(inv => inv.IsActive && inv.Quantity > 0)));

    /// <summary>
    /// مقدار را به‌صورت ثابت (نه متغیر بسته‌شده) در عبارت می‌گذارد؛ کلید کش از متن عبارت ساخته می‌شود
    /// و متغیر بسته‌شده مقدارش را در آن متن نشان نمی‌دهد.
    /// </summary>
    private static Expression<Func<Product, bool>> Bind<TArg>(Expression<Func<Product, TArg, bool>> template, TArg value)
    {
        var body = new ReplaceExpressionVisitor(template.Parameters[1], Expression.Constant(value, typeof(TArg)))
            .Visit(template.Body)!;
        return Expression.Lambda<Func<Product, bool>>(body, template.Parameters[0]);
    }

    private static Expression<Func<Product, bool>> CombineAnd(
        Expression<Func<Product, bool>> left,
        Expression<Func<Product, bool>> right)
    {
        var parameter = Expression.Parameter(typeof(Product), "x");
        var leftBody = new ReplaceExpressionVisitor(left.Parameters[0], parameter).Visit(left.Body)!;
        var rightBody = new ReplaceExpressionVisitor(right.Parameters[0], parameter).Visit(right.Body)!;
        return Expression.Lambda<Func<Product, bool>>(Expression.AndAlso(leftBody, rightBody), parameter);
    }

    private static Expression<Func<Product, bool>> Negate(Expression<Func<Product, bool>> expression)
        => Expression.Lambda<Func<Product, bool>>(Expression.Not(expression.Body), expression.Parameters[0]);

    private static IReadOnlyList<ISortDefinition<Product>> PresetSorts(ProductListSort preset) => preset switch
    {
        ProductListSort.Newest => new ISortDefinition<Product>[]
        {
            new PresetSort((Expression<Func<Product, DateTime>>)(p => p.CreatedOn), true),
            new PresetSort((Expression<Func<Product, int>>)(p => p.ProductId), true)
        },
        ProductListSort.Rating => new ISortDefinition<Product>[]
        {
            new PresetSort((Expression<Func<Product, double>>)(p => p.AverageRating), true),
            new PresetSort((Expression<Func<Product, int>>)(p => p.ReviewCount), true),
            new PresetSort((Expression<Func<Product, int>>)(p => p.ProductId), false)
        },
        _ => new ISortDefinition<Product>[]
        {
            new PresetSort((Expression<Func<Product, string>>)(p => p.Name), false),
            new PresetSort((Expression<Func<Product, int>>)(p => p.ProductId), false)
        }
    };

    private sealed class PresetSort : ISortDefinition<Product>
    {
        public PresetSort(LambdaExpression keySelector, bool descending)
        {
            KeySelector = keySelector;
            Descending = descending;
        }

        public LambdaExpression KeySelector { get; }
        public bool Descending { get; }
    }

    #endregion

    #region Commands

    public async Task<ProductDto> CreateAsync(CreateProductDto dto, CancellationToken cancellationToken = default)
    {
        using var activity = ActivitySource.StartActivity("Product.Create", ActivityKind.Internal);
        activity?.SetTag("product.name", dto.Name);
        activity?.SetTag("product.subcategory_id", dto.SubcategoryId);

        _logger.LogInformation("Creating product with name: {ProductName}", dto.Name);

        // Batch 49 (F-30): پیش از تراکنش، تا 422 در catch عمومی به PRODUCT_CREATE_ERROR تبدیل نشود.
        if (dto.BrandId.HasValue)
            await EnsureBrandAssignableAsync(dto.BrandId.Value, cancellationToken);

        if (dto.CategoryId.HasValue)
            await EnsureCategoryAssignableAsync(dto.CategoryId.Value, cancellationToken);

        await _unitOfWork.BeginTransactionAsync(cancellationToken);

        try
        {
            var subcategory = await EnsureValidProductCreationAsync(dto, cancellationToken);
            var entity = _mapper.Map<Product>(dto);
            entity.CategoryId ??= subcategory?.CategoryId;
            entity.Slug = await ResolveUniqueSlugAsync(ProductSlug.FromName(dto.Name), null, cancellationToken);
            await _unitOfWork.Repository<Product>().AddAsync(entity, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            // Phase 7 (R26): فروشنده فقط روی واریانت می‌تواند پیشنهاد فروش بسازد.
            // بدون واریانت پیش‌فرض، هر محصول تازه‌ساخته‌شده عملاً غیرقابل عرضه بود.
            // Batch 61: بارکد محصول به واریانت پیش‌فرض منتقل می‌شود.
            await _unitOfWork.Repository<ProductVariant>().AddAsync(
                new ProductVariant
                {
                    ProductId = entity.ProductId,
                    Name = DefaultVariantName,
                    Barcode = string.IsNullOrWhiteSpace(dto.Barcode) ? null : dto.Barcode,
                    IsActive = true
                },
                cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            if (_cacheService != null)
            {
                await _cacheService.SetAsync("products:version", Guid.NewGuid().ToString("N"), TimeSpan.FromDays(7), cancellationToken);
            }

            _logger.LogInformation("Product created successfully with ID: {ProductId}", entity.ProductId);
            activity?.SetTag("product.id", entity.ProductId);
            activity?.SetStatus(ActivityStatusCode.Ok);
            return await LoadProductDtoAsync(entity.ProductId, cancellationToken) ?? _mapper.Map<ProductDto>(entity);
        }
        catch (AppException)
        {
            // اگر خطای تجاری است، فقط rollback و دوباره پرتاب کن (بدون تغییر پیام)
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            activity?.SetStatus(ActivityStatusCode.Error);
            throw;
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            _logger.LogError(ex, "Error creating product: {ProductName}", dto.Name);
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            throw;
        }
    }

    public async Task<ProductDto?> UpdateAsync(
        UpdateProductDto dto,
        CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Updating product with ID: {ProductId}", dto.ProductId);

        try
        {
            var entity = await _unitOfWork.Repository<Product>().GetByIdAsync(dto.ProductId, cancellationToken);
            if (entity == null)
            {
                _logger.LogWarning("Product not found: {ProductId}", dto.ProductId);
                return null;
            }

            if (!string.Equals(entity.Name, dto.Name, StringComparison.OrdinalIgnoreCase))
            {
                var exists = await _unitOfWork.Repository<Product>()
                    .AnyAsync(x => x.Name == dto.Name && x.ProductId != dto.ProductId, cancellationToken);
                if (exists)
                    throw new ConflictException("محصولی با این نام قبلاً ثبت شده است", "PRODUCT_NAME_DUPLICATE");
            }

            // Batch 49 (F-30): فقط برند تازه بررسی می‌شود؛ ذخیرهٔ دوبارهٔ محصولی که برندش بعداً
            // غیرفعال شده، نباید رد شود. null یعنی «بدون تغییر» (ProductProfile).
            // Batch 49b: اعتبارسنج HTTP همین را 422 می‌کند؛ این بررسی برای فراخوانی مستقیم سرویس است.
            if (dto.ClearBrand && dto.BrandId.HasValue)
                throw new UnprocessableEntityException(
                    BusinessLogic.Validators.Products.UpdateProductDtoValidator.ClearBrandWithBrandIdMessage,
                    "INVALID_BRAND");

            if (dto.BrandId.HasValue && dto.BrandId != entity.BrandId)
                await EnsureBrandAssignableAsync(dto.BrandId.Value, cancellationToken);

            if (dto.CategoryId.HasValue && dto.CategoryId != entity.CategoryId)
                await EnsureCategoryAssignableAsync(dto.CategoryId.Value, cancellationToken);

            // Batch 61: نام که عوض شود، شناسهٔ سئو هم بازسازی می‌شود (یکتا با پسوند عددی).
            var nameChanged = !string.Equals(entity.Name, dto.Name, StringComparison.Ordinal);
            if (nameChanged)
                entity.Slug = await ResolveUniqueSlugAsync(ProductSlug.FromName(dto.Name), entity.ProductId, cancellationToken);

            _mapper.Map(dto, entity);

            _unitOfWork.Repository<Product>().Update(entity);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            if (_cacheService != null)
            {
                await _cacheService.SetAsync("products:version", Guid.NewGuid().ToString("N"), TimeSpan.FromDays(7), cancellationToken);
                await _cacheService.RemoveAsync($"products:{dto.ProductId}", cancellationToken);
            }

            _logger.LogInformation("Product updated successfully: {ProductId}", dto.ProductId);
            return await GetByIdAsync(entity.ProductId, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating product: {ProductId}", dto.ProductId);
            throw;
        }
    }

    public async Task<bool> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Deleting product: {ProductId}", id);
        await _unitOfWork.BeginTransactionAsync(cancellationToken);

        try
        {
            var entity = await _unitOfWork.Repository<Product>().GetByIdAsync(id, cancellationToken);
            if (entity == null || !entity.IsActive)
            {
                _logger.LogWarning("Product not found or inactive: {ProductId}", id);
                await _unitOfWork.RollbackTransactionAsync(cancellationToken);
                return false;
            }

            entity.IsActive = false;
            _unitOfWork.Repository<Product>().Update(entity);

            // Batch 6 (F-15): پیشنهادهای فروشِ واریانت‌های این محصول هم غیرفعال می‌شوند؛
            // پیش‌تر Active می‌ماندند و محصول حذف‌شده با شناسهٔ Listing قابل خرید بود.
            var listings = await _unitOfWork.Repository<SellerProduct>()
                .ListAsync(
                    new Spec<SellerProduct>()
                        .Where(l => l.Variant.ProductId == id && l.Status != SellerProductStatus.Inactive)
                        .AsTracking(),
                    cancellationToken);

            foreach (var listing in listings)
            {
                listing.Status = SellerProductStatus.Inactive;
                _unitOfWork.Repository<SellerProduct>().Update(listing);
            }

            await _auditService.RecordAsync(
                "Product.Deleted",
                nameof(Product),
                entity.ProductId.ToString(),
                $"name={entity.Name} | deactivatedListings={listings.Count}",
                cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            if (_cacheService != null)
            {
                await _cacheService.SetAsync("products:version", Guid.NewGuid().ToString("N"), TimeSpan.FromDays(7), cancellationToken);
                await _cacheService.RemoveAsync($"products:{id}", cancellationToken);
            }

            _logger.LogInformation("Product soft deleted successfully: {ProductId}", id);
            return true;
        }
        catch (AppException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            _logger.LogError(ex, "Error deleting product: {ProductId}", id);
            throw;
        }
    }

    #endregion

    #region Validation

    private async Task<ProductSubcategory?> EnsureValidProductCreationAsync(
        CreateProductDto dto,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new BusinessException("نام محصول الزامی است.", "PRODUCT_NAME_REQUIRED");

        if (dto.SubcategoryId <= 0)
            throw new BusinessException("زیردسته‌بندی نامعتبر است.", "INVALID_SUBCATEGORY");

        var subcategoryRepo = _unitOfWork.Repository<ProductSubcategory>();
        var subcategory = await subcategoryRepo.GetByIdAsync(dto.SubcategoryId, cancellationToken);
        if (subcategory is null)
        {
            var subcategoryExists = await subcategoryRepo.AnyAsync(x => x.SubcategoryId == dto.SubcategoryId, cancellationToken);
            if (!subcategoryExists)
                throw new NotFoundException("زیردسته‌بندی انتخاب‌شده وجود ندارد.", "SUBCATEGORY_NOT_FOUND");
        }

        var duplicateName = await _unitOfWork.Repository<Product>()
            .AnyAsync(x => x.Name == dto.Name, cancellationToken);
        if (duplicateName)
            throw new ConflictException("محصولی با این نام قبلاً ثبت شده است.", "PRODUCT_NAME_DUPLICATE");

        return subcategory;
    }

    private async Task EnsureCategoryAssignableAsync(int categoryId, CancellationToken cancellationToken)
    {
        var categoryRepo = _unitOfWork.Repository<ProductCategory>();
        if (categoryRepo is null)
            return;

        var assignable = await categoryRepo.AnyAsync(c => c.CategoryId == categoryId && c.IsActive, cancellationToken);
        if (!assignable)
            throw new UnprocessableEntityException("دسته‌بندی انتخاب‌شده وجود ندارد یا غیرفعال است.", "INVALID_CATEGORY");
    }

    private async Task<IReadOnlyCollection<int>> ResolveDescendantCategoryIdsAsync(int rootCategoryId, CancellationToken cancellationToken)
    {
        var categoryRepo = _unitOfWork.Repository<ProductCategory>();
        if (categoryRepo is null)
            return new[] { rootCategoryId };

        var allCategories = await categoryRepo.ListAsync(
            new Spec<ProductCategory>().Where(c => c.IsActive),
            cancellationToken);

        var root = allCategories.FirstOrDefault(c => c.CategoryId == rootCategoryId);
        if (root is null)
            return new[] { rootCategoryId };

        var ids = new HashSet<int> { rootCategoryId };

        if (!string.IsNullOrWhiteSpace(root.MaterializedPath) && root.MaterializedPath.Length > 1)
        {
            foreach (var c in allCategories)
            {
                if (!string.IsNullOrWhiteSpace(c.MaterializedPath)
                    && c.MaterializedPath.StartsWith(root.MaterializedPath, StringComparison.Ordinal))
                {
                    ids.Add(c.CategoryId);
                }
            }
        }

        var queue = new Queue<int>(ids);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var child in allCategories.Where(c => c.ParentCategoryId == current))
            {
                if (ids.Add(child.CategoryId))
                    queue.Enqueue(child.CategoryId);
            }
        }

        return ids;
    }

    private async Task HydrateCategoryPathsAsync(IEnumerable<ProductDto> products, CancellationToken cancellationToken)
    {
        var list = products.Where(p => p.CategoryId > 0).ToList();
        if (list.Count == 0)
            return;

        var categoryRepo = _unitOfWork.Repository<ProductCategory>();
        if (categoryRepo is null)
            return;

        var allCategories = await categoryRepo.ListAsync(
            new Spec<ProductCategory>().Where(c => c.IsActive),
            cancellationToken);

        if (allCategories.Count == 0)
            return;

        var byId = allCategories.ToDictionary(c => c.CategoryId);

        foreach (var product in list)
        {
            if (!byId.TryGetValue(product.CategoryId, out var leaf))
                continue;

            var chain = new List<CategoryBreadcrumbDto>();
            var visited = new HashSet<int>();
            var current = leaf;
            var guard = 0;

            while (current is not null && visited.Add(current.CategoryId) && guard++ < 16)
            {
                chain.Add(new CategoryBreadcrumbDto
                {
                    CategoryId = current.CategoryId,
                    Name = current.CategoryName,
                    Slug = current.Slug,
                    Depth = current.Depth
                });

                current = current.ParentCategoryId.HasValue && byId.TryGetValue(current.ParentCategoryId.Value, out var parent)
                    ? parent
                    : null;
            }

            chain.Reverse();
            product.CategoryPath = chain;
        }
    }

    /// <summary>
    /// Batch 49 (F-30): برند انتخاب‌شده باید وجود داشته باشد و فعال باشد.
    /// </summary>
    private async Task EnsureBrandAssignableAsync(int brandId, CancellationToken cancellationToken)
    {
        var assignable = await _unitOfWork.Repository<Brand>()
            .AnyAsync(b => b.BrandId == brandId && b.IsActive, cancellationToken);

        if (!assignable)
            throw new UnprocessableEntityException("برند انتخاب‌شده وجود ندارد یا غیرفعال است.", "INVALID_BRAND");
    }

    /// <summary>
    /// Batch 61 (S9): شناسهٔ یکتای سئو؛ در تصادم پسوند عددی اضافه می‌شود.
    /// </summary>
    private async Task<string> ResolveUniqueSlugAsync(
        string baseSlug,
        int? excludeProductId,
        CancellationToken cancellationToken)
    {
        var slug = baseSlug;
        var suffix = 2;

        while (await _unitOfWork.Repository<Product>()
                   .AnyAsync(p => p.Slug == slug && (excludeProductId == null || p.ProductId != excludeProductId),
                       cancellationToken))
        {
            var suffixText = $"-{suffix++}";
            var trimmed = baseSlug.Length + suffixText.Length > 120
                ? baseSlug[..Math.Max(1, 120 - suffixText.Length)]
                : baseSlug;
            slug = trimmed.Trim('-') + suffixText;
        }

        return slug;
    }

    /// <summary>Batch 61: پروجکشن کامل بدون دخالت کش (برای پاسخ تازهٔ ساخت).</summary>
    private async Task<ProductDto?> LoadProductDtoAsync(int id, CancellationToken cancellationToken)
    {
        var spec = new Spec<Product>().Where(p => p.ProductId == id && p.IsActive);
        var dto = await _unitOfWork.Repository<Product>()
            .FirstOrDefaultAsync(spec, ProductQueryConfig.Projection, cancellationToken);
        if (dto is not null)
            await HydrateCategoryPathsAsync(new[] { dto }, cancellationToken);
        return dto;
    }

    /// <summary>Batch 61: محصول فعال بر اساس شناسهٔ سئو؛ null اگر نباشد یا حذف‌شده باشد.</summary>
    public async Task<ProductDto?> GetBySlugAsync(string slug, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(slug))
            return null;

        var normalized = slug.Trim();
        var spec = new Spec<Product>().Where(p => p.Slug == normalized && p.IsActive);
        var dto = await _unitOfWork.Repository<Product>()
            .FirstOrDefaultAsync(spec, ProductQueryConfig.Projection, cancellationToken);
        if (dto is not null)
            await HydrateCategoryPathsAsync(new[] { dto }, cancellationToken);
        return dto;
    }

    #endregion

    #region Phase 6 — Variants & Attributes

    public async Task<ProductVariantDto> CreateVariantAsync(
        CreateProductVariantDto dto,
        CancellationToken cancellationToken = default)
    {
        var product = await _unitOfWork.Repository<Product>().GetByIdAsync(dto.ProductId, cancellationToken);
        if (product is null)
            throw new NotFoundException("محصول یافت نشد.", "PRODUCT_NOT_FOUND");

        var sku = string.IsNullOrWhiteSpace(dto.Sku) ? null : dto.Sku.Trim();

        if (sku is not null)
        {
            var duplicateSku = await _unitOfWork.Repository<ProductVariant>()
                .AnyAsync(v => v.Sku == sku, cancellationToken);
            if (duplicateSku)
                throw new ConflictException("این SKU قبلاً استفاده شده است.", "SKU_ALREADY_EXISTS");
        }

        // ویژگی‌ها باید متعلق به همین محصول باشند، وگرنه واریانت به ویژگی محصول دیگری وصل می‌شود.
        var attributeIds = dto.Attributes.Select(a => a.AttributeId).Distinct().ToList();
        if (attributeIds.Count > 0)
        {
            var owned = await _unitOfWork.Repository<ProductAttribute>()
                .ListAsync(new Spec<ProductAttribute>()
                    .Where(a => a.ProductId == dto.ProductId && attributeIds.Contains(a.AttributeId)),
                    cancellationToken);

            var missing = attributeIds.Except(owned.Select(a => a.AttributeId)).ToList();
            if (missing.Count > 0)
                throw new BusinessException(
                    $"ویژگی‌های {string.Join(", ", missing)} به این محصول تعلق ندارند.",
                    "ATTRIBUTE_NOT_IN_PRODUCT");
        }

        var variant = new ProductVariant
        {
            ProductId = dto.ProductId,
            Name = dto.Name,
            Sku = sku,
            Barcode = dto.Barcode,
            IsActive = dto.IsActive
        };

        await _unitOfWork.Repository<ProductVariant>().AddAsync(variant, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        foreach (var input in dto.Attributes)
        {
            await _unitOfWork.Repository<ProductAttributeValue>().AddAsync(
                new ProductAttributeValue
                {
                    VariantId = variant.VariantId,
                    AttributeId = input.AttributeId,
                    Value = input.Value
                },
                cancellationToken);
        }

        if (dto.Attributes.Count > 0)
            await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Variant {VariantId} created for product {ProductId}", variant.VariantId, dto.ProductId);

        return await BuildVariantDtoAsync(variant, cancellationToken);
    }

    public async Task<IReadOnlyList<ProductVariantDto>> GetVariantsAsync(
        int productId,
        CancellationToken cancellationToken = default)
    {
        var variants = await _unitOfWork.Repository<ProductVariant>()
            .ListAsync(new Spec<ProductVariant>()
                .Where(v => v.ProductId == productId)
                .OrderBy(v => v.VariantId),
                cancellationToken);

        var result = new List<ProductVariantDto>(variants.Count);
        foreach (var variant in variants)
            result.Add(await BuildVariantDtoAsync(variant, cancellationToken));

        return result;
    }

    public async Task<VariantAttributeDto> CreateAttributeAsync(
        CreateProductAttributeDto dto,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new BusinessException("نام ویژگی الزامی است.", "ATTRIBUTE_NAME_REQUIRED");

        var product = await _unitOfWork.Repository<Product>().GetByIdAsync(dto.ProductId, cancellationToken);
        if (product is null)
            throw new NotFoundException("محصول یافت نشد.", "PRODUCT_NOT_FOUND");

        var name = dto.Name.Trim();

        var duplicate = await _unitOfWork.Repository<ProductAttribute>()
            .AnyAsync(a => a.ProductId == dto.ProductId && a.Name == name, cancellationToken);
        if (duplicate)
            throw new ConflictException("این ویژگی برای محصول ثبت شده است.", "ATTRIBUTE_ALREADY_EXISTS");

        var attribute = new ProductAttribute
        {
            ProductId = dto.ProductId,
            Name = name,
            Type = dto.Type
        };

        await _unitOfWork.Repository<ProductAttribute>().AddAsync(attribute, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new VariantAttributeDto
        {
            AttributeId = attribute.AttributeId,
            Name = attribute.Name,
            Type = attribute.Type,
            Value = string.Empty
        };
    }

    public async Task<IReadOnlyList<VariantAttributeDto>> GetAttributesAsync(
        int productId,
        CancellationToken cancellationToken = default)
    {
        var product = await _unitOfWork.Repository<Product>().GetByIdAsync(productId, cancellationToken);
        if (product is null)
            throw new NotFoundException("محصول یافت نشد.", "PRODUCT_NOT_FOUND");

        var attributes = await _unitOfWork.Repository<ProductAttribute>()
            .ListAsync(new Spec<ProductAttribute>()
                .Where(a => a.ProductId == productId)
                .OrderBy(a => a.AttributeId),
                cancellationToken);

        return attributes.Select(a => new VariantAttributeDto
        {
            AttributeId = a.AttributeId,
            Name = a.Name,
            Type = a.Type,
            Value = string.Empty
        }).ToList();
    }

    public async Task<ProductVariantDto?> UpdateVariantAsync(int variantId, UpdateProductVariantDto dto, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Updating variant {VariantId}", variantId);

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var variant = await _unitOfWork.Repository<ProductVariant>().GetByIdAsync(variantId, cancellationToken);
            if (variant == null)
                return null;

            // Validate SKU uniqueness if changed
            var sku = string.IsNullOrWhiteSpace(dto.Sku) ? null : dto.Sku.Trim();
            if (sku is not null && sku != variant.Sku)
            {
                var duplicateSku = await _unitOfWork.Repository<ProductVariant>()
                    .AnyAsync(v => v.Sku == sku && v.VariantId != variantId, cancellationToken);
                if (duplicateSku)
                    throw new ConflictException("این SKU قبلاً استفاده شده است.", "SKU_ALREADY_EXISTS");
            }

            // Validate attributes belong to the same product
            var attributeIds = dto.Attributes.Select(a => a.AttributeId).Distinct().ToList();
            if (attributeIds.Count > 0)
            {
                var owned = await _unitOfWork.Repository<ProductAttribute>()
                    .ListAsync(new Spec<ProductAttribute>()
                        .Where(a => a.ProductId == variant.ProductId && attributeIds.Contains(a.AttributeId)),
                        cancellationToken);

                var missing = attributeIds.Except(owned.Select(a => a.AttributeId)).ToList();
                if (missing.Count > 0)
                    throw new BusinessException(
                        $"ویژگی‌های {string.Join(", ", missing)} به این محصول تعلق ندارند.",
                        "ATTRIBUTE_NOT_IN_PRODUCT");
            }

            // Update variant properties
            variant.Name = dto.Name;
            variant.Sku = sku;
            variant.Barcode = dto.Barcode;
            variant.IsActive = dto.IsActive;

            _unitOfWork.Repository<ProductVariant>().Update(variant);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            // Update attributes if provided
            if (dto.Attributes.Count > 0)
            {
                // Get existing attribute values for this variant WITH TRACKING so we can update them
                var existingValues = await _unitOfWork.Repository<ProductAttributeValue>()
                    .ListAsync(new Spec<ProductAttributeValue>().Where(v => v.VariantId == variantId).AsTracking(), cancellationToken);

                // Create a lookup of existing values by AttributeId
                var existingByAttributeId = existingValues.ToDictionary(v => v.AttributeId);
                var incomingAttributeIds = dto.Attributes.Select(a => a.AttributeId).ToHashSet();

                // Remove attribute values that are no longer in the update
                foreach (var existing in existingValues)
                {
                    if (!incomingAttributeIds.Contains(existing.AttributeId))
                    {
                        _unitOfWork.Repository<ProductAttributeValue>().Delete(existing);
                    }
                }

                // Update existing or add new attribute values
                foreach (var input in dto.Attributes)
                {
                    if (existingByAttributeId.TryGetValue(input.AttributeId, out var existing))
                    {
                        // Update existing (already tracked because of AsTracking())
                        existing.Value = input.Value;
                        // No need to call Update() - EF Core tracks changes automatically for tracked entities
                    }
                    else
                    {
                        // Add new
                        await _unitOfWork.Repository<ProductAttributeValue>().AddAsync(
                            new ProductAttributeValue
                            {
                                VariantId = variantId,
                                AttributeId = input.AttributeId,
                                Value = input.Value
                            },
                            cancellationToken);
                    }
                }

                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }

            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            _logger.LogInformation("Variant {VariantId} updated successfully", variantId);

            return await BuildVariantDtoAsync(variant, cancellationToken);
        }
        catch (AppException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            _logger.LogError(ex, "Error updating variant: {VariantId}", variantId);
            throw;
        }
    }

    public async Task<bool> DeleteVariantAsync(int variantId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Deleting variant {VariantId}", variantId);

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            var variant = await _unitOfWork.Repository<ProductVariant>().GetByIdAsync(variantId, cancellationToken);
            if (variant == null)
                return false;

            // Check for active listings (SellerProduct) referencing this variant
            var hasActiveListings = await _unitOfWork.Repository<SellerProduct>()
                .AnyAsync(l => l.VariantId == variantId && l.Status == SellerProductStatus.Active, cancellationToken);

            if (hasActiveListings)
            {
                _logger.LogWarning("Cannot delete variant {VariantId} - has active listings", variantId);
                await _unitOfWork.RollbackTransactionAsync(cancellationToken);
                throw new ConflictException(
                    "این واریانت پیشنهاد فروش فعال دارد و قابل حذف نیست. ابتدا پیشنهادهای فروش را غیرفعال کنید.",
                    "VARIANT_HAS_ACTIVE_LISTINGS");
            }

            // Check for OrderItems referencing this variant via listings
            var listingIds = await _unitOfWork.Repository<SellerProduct>()
                .ListAsync(new Spec<SellerProduct>().Where(l => l.VariantId == variantId), cancellationToken);

            var listingIdsList = listingIds.Select(l => l.ListingId).ToList();

            if (listingIdsList.Count > 0)
            {
                var hasOrderItems = await _unitOfWork.Repository<OrderItem>()
                    .AnyAsync(oi => listingIdsList.Contains(oi.ListingId), cancellationToken);

                if (hasOrderItems)
                {
                    _logger.LogWarning("Cannot delete variant {VariantId} - has order items", variantId);
                    await _unitOfWork.RollbackTransactionAsync(cancellationToken);
                    throw new ConflictException(
                        "این واریант دارای سفارش ثبت‌شده است و قابل حذف نیست.",
                        "VARIANT_HAS_ORDERS");
                }
            }

            // Delete attribute values first
            var attrValues = await _unitOfWork.Repository<ProductAttributeValue>()
                .ListAsync(new Spec<ProductAttributeValue>().Where(v => v.VariantId == variantId), cancellationToken);

            foreach (var av in attrValues)
            {
                _unitOfWork.Repository<ProductAttributeValue>().Delete(av);
            }

            // Delete the variant
            _unitOfWork.Repository<ProductVariant>().Delete(variant);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            _logger.LogInformation("Variant {VariantId} deleted successfully", variantId);

            return true;
        }
        catch (AppException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }
        catch (Exception ex)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            _logger.LogError(ex, "Error deleting variant: {VariantId}", variantId);
            throw;
        }
    }

    /// <summary>
    /// مقادیر ویژگی‌ها در کوئری جدا خوانده می‌شوند تا به ThenInclude نیاز نباشد
    /// (Spec فقط Include تک‌سطحی دارد).
    /// </summary>
    private async Task<ProductVariantDto> BuildVariantDtoAsync(
        ProductVariant variant,
        CancellationToken cancellationToken)
    {
        var values = await _unitOfWork.Repository<ProductAttributeValue>()
            .ListAsync(new Spec<ProductAttributeValue>()
                .Where(v => v.VariantId == variant.VariantId),
                cancellationToken);

        var attributeIds = values.Select(v => v.AttributeId).Distinct().ToList();

        var attributes = attributeIds.Count == 0
            ? new List<ProductAttribute>()
            : (await _unitOfWork.Repository<ProductAttribute>()
                .ListAsync(new Spec<ProductAttribute>().Where(a => attributeIds.Contains(a.AttributeId)),
                    cancellationToken)).ToList();

        var dto = _mapper.Map<ProductVariantDto>(variant);
        dto.Attributes = values
            .OrderBy(v => v.AttributeId)
            .Select(v =>
            {
                var attribute = attributes.FirstOrDefault(a => a.AttributeId == v.AttributeId);
                return new VariantAttributeDto
                {
                    AttributeId = v.AttributeId,
                    Name = attribute?.Name ?? string.Empty,
                    Type = attribute?.Type ?? AttributeType.Text,
                    Value = v.Value
                };
            })
            .ToList();

        var listings = await _unitOfWork.Repository<SellerProduct>()
            .ListAsync(new Spec<SellerProduct>()
                .Where(l => l.VariantId == variant.VariantId && l.Status == SellerProductStatus.Active)
                .Include(l => l.Seller)
                .Include(l => l.Inventories),
                cancellationToken);

        dto.Listings = listings
            .Select(l => new VariantListingDto
            {
                ListingId = l.ListingId,
                SellerId = l.SellerId,
                SellerStoreName = l.Seller?.StoreName ?? string.Empty,
                Price = l.Price,
                AvailableQuantity = l.Inventories.Where(inv => inv.IsActive).Sum(inv => inv.Quantity)
            })
            .Where(l => l.AvailableQuantity > 0)
            .OrderBy(l => l.Price)
            .ToList();

        return dto;
    }

    #endregion
}