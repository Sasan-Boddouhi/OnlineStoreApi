using Application.Common.Helpers;
using Application.Common.Queries;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.Catalog;
using BusinessLogic.DTOs.Merchandising;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using BusinessLogic.Specifications.Products;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Globalization;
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
    private readonly TimeProvider _timeProvider;

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public ProductService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ICurrentUserService currentUserService,
        IAuditService auditService,
        ILogger<ProductService> logger,
        ICacheService? cacheService = null,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _currentUserService = currentUserService;
        _auditService = auditService;
        _logger = logger;
        _cacheService = cacheService;
        _timeProvider = timeProvider ?? TimeProvider.System;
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

        // Batch 60 (API-10) / Phase 16 (Batch 95/97): شرط‌های نوع‌دار پیش از ساخت کلید کش در خود query ادغام می‌شوند.
        // در صورت فیلتر روی categoryId، همهٔ دسته‌های زیرشاخه (درخت چندسطحی) نیز در بر گرفته می‌شوند.
        IReadOnlyCollection<int>? expandedCategoryIds = criteria.CategoryId.HasValue
            ? await ResolveDescendantCategoryIdsAsync(criteria.CategoryId.Value, cancellationToken)
            : null;

        var resolvedAttrFilters = await ResolveAttributeFiltersAsync(criteria.Attrs, cancellationToken);

        query = ApplyCriteria(query, criteria, expandedCategoryIds, resolvedAttrFilters, UtcNow);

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
            await HydrateProductEnrichmentAsync(items, cancellationToken);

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
            {
                await HydrateCategoryPathsAsync(new[] { result }, cancellationToken);
                await HydrateProductEnrichmentAsync(new[] { result }, cancellationToken);
            }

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
    private sealed record ResolvedAttrFilter(
        int AttributeDefinitionId,
        AttributeDataType DataType,
        string[] Values,
        bool? BoolValue,
        decimal? MinNumber,
        decimal? MaxNumber,
        bool Unmatched);

    private static QueryContract<Product> ApplyCriteria(
        QueryContract<Product> query,
        ProductListCriteria criteria,
        IReadOnlyCollection<int>? expandedCategoryIds = null,
        IReadOnlyList<ResolvedAttrFilter>? attrFilters = null,
        DateTime? nowUtc = null)
    {
        var filter = query.Filter;

        void AddCondition(Expression<Func<Product, bool>> condition)
            => filter = filter is null ? condition : CombineAnd(filter, condition);

        var q = criteria.Q?.Trim();
        if (!string.IsNullOrEmpty(q))
        {
            var normQ = PersianTextNormalizer.Normalize(q);
            var searchTerm = string.IsNullOrEmpty(normQ) ? q : normQ;
            AddCondition(Bind<string, string>((p, raw, s) =>
                p.Name.Contains(raw)
                || p.Name.Contains(s)
                || (p.Description != null && (p.Description.Contains(raw) || p.Description.Contains(s)))
                || (p.ShortDescription != null && (p.ShortDescription.Contains(raw) || p.ShortDescription.Contains(s)))
                || (p.NormalizedSearchText != null && p.NormalizedSearchText.Contains(s))
                || (p.Brand != null && (p.Brand.Name.Contains(raw) || p.Brand.Name.Contains(s)))
                || p.Variants.Any(v => v.IsActive && ((v.Sku != null && (v.Sku.Contains(raw) || v.Sku.ToLower().Contains(s))) || (v.Barcode != null && (v.Barcode.Contains(raw) || v.Barcode.ToLower().Contains(s))))),
                q, searchTerm));
        }

        if (criteria.CategoryId is int categoryId)
        {
            if (expandedCategoryIds is { Count: > 1 })
            {
                var ids = expandedCategoryIds.OrderBy(i => i).ToArray();
                AddCondition(Bind<int[]>(
                    (p, set) => (p.CategoryId.HasValue && set.Contains(p.CategoryId.Value))
                                || (p.Subcategory != null && set.Contains(p.Subcategory.CategoryId)),
                    ids));
            }
            else
            {
                AddCondition(Bind<int>(
                    (p, id) => p.CategoryId == id || (p.Subcategory != null && p.Subcategory.CategoryId == id),
                    categoryId));
            }
        }

        if (criteria.SubcategoryId is int subcategoryId)
            AddCondition(Bind<int>((p, id) => p.SubcategoryId == id, subcategoryId));

        if (criteria.BrandId is int brandId)
            AddCondition(Bind<int?>((p, id) => p.BrandId == id, brandId));

        var tagSlug = criteria.Tag?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(tagSlug))
            AddCondition(Bind<string>((p, slug) => p.TagLinks.Any(tl => tl.Tag.IsActive && tl.Tag.Slug == slug), tagSlug));

        if (criteria.InStock is bool inStock)
            AddCondition(inStock ? InStock : Negate(InStock));

        // Phase 17 (Batch 115): وقتی هر دو minPrice و maxPrice داده شوند، باید یک لیستینگ واحد هر دو شرط را برآورده کند.
        // استفاده از Bind برای قرار گرفتن مقدار ثابت در کلید کش (جلوگیری از cache poisoning).
        if (criteria.MinPrice is decimal minPrice && criteria.MaxPrice is decimal maxPrice)
        {
            AddCondition(Bind<decimal, decimal>((p, min, max) => p.Variants.Any(v => v.IsActive && v.Listings.Any(l =>
                l.Status == SellerProductStatus.Active
                && l.Seller != null
                && l.Seller.Status == SellerStatus.Approved
                && l.Seller.IsActive
                && l.Price >= min
                && l.Price <= max)), minPrice, maxPrice));
        }
        else if (criteria.MinPrice is decimal onlyMinPrice)
        {
            AddCondition(Bind<decimal>((p, min) => p.Variants.Any(v => v.IsActive && v.Listings.Any(l =>
                l.Status == SellerProductStatus.Active
                && l.Seller != null
                && l.Seller.Status == SellerStatus.Approved
                && l.Seller.IsActive
                && l.Price >= min)), onlyMinPrice));
        }
        else if (criteria.MaxPrice is decimal onlyMaxPrice)
        {
            AddCondition(Bind<decimal>((p, max) => p.Variants.Any(v => v.IsActive && v.Listings.Any(l =>
                l.Status == SellerProductStatus.Active
                && l.Seller != null
                && l.Seller.Status == SellerStatus.Approved
                && l.Seller.IsActive
                && l.Price <= max)), onlyMaxPrice));
        }

        if (criteria.HasDiscount is bool hasDiscount)
        {
            // Phase 17 (Batch 112): گردکردن به دقیقه تا کلید کش hasDiscount در هر تیک عوض نشود.
            var rawNow = nowUtc ?? TimeProvider.System.GetUtcNow().UtcDateTime;
            var now = new DateTime(rawNow.Year, rawNow.Month, rawNow.Day, rawNow.Hour, rawNow.Minute, 0, DateTimeKind.Utc);
            var onSale = Bind<DateTime>((p, current) => p.Variants.Any(v => v.IsActive && v.Listings.Any(l =>
                l.Status == SellerProductStatus.Active
                && l.Seller != null
                && l.Seller.Status == SellerStatus.Approved
                && l.Seller.IsActive
                && l.CompareAtPrice != null
                && l.CompareAtPrice > l.Price
                && (l.SaleStartsAtUtc == null || l.SaleStartsAtUtc <= current)
                && (l.SaleEndsAtUtc == null || l.SaleEndsAtUtc >= current))), now);

            AddCondition(hasDiscount ? onSale : Negate(onSale));
        }

        if (attrFilters is { Count: > 0 })
        {
            foreach (var af in attrFilters)
            {
                if (af.Unmatched)
                {
                    AddCondition(p => false);
                    continue;
                }

                var defId = af.AttributeDefinitionId;
                switch (af.DataType)
                {
                    case AttributeDataType.Select:
                    case AttributeDataType.MultiSelect:
                    case AttributeDataType.ColorSwatch:
                        var vals = af.Values;
                        AddCondition(Bind<int, string[]>(
                            (p, id, allowed) => p.SpecValues.Any(sv =>
                                sv.AttributeDefinitionId == id
                                && sv.AttributeOption != null
                                && allowed.Contains(sv.AttributeOption.Value)),
                            defId, vals));
                        break;

                    case AttributeDataType.Boolean when af.BoolValue.HasValue:
                        AddCondition(Bind<int, bool>(
                            (p, id, expected) => p.SpecValues.Any(sv =>
                                sv.AttributeDefinitionId == id && sv.BoolValue == expected),
                            defId, af.BoolValue.Value));
                        break;

                    case AttributeDataType.Number:
                        if (af.MinNumber.HasValue)
                            AddCondition(Bind<int, decimal>(
                                (p, id, min) => p.SpecValues.Any(sv =>
                                    sv.AttributeDefinitionId == id && sv.NumberValue != null && sv.NumberValue >= min),
                                defId, af.MinNumber.Value));
                        if (af.MaxNumber.HasValue)
                            AddCondition(Bind<int, decimal>(
                                (p, id, max) => p.SpecValues.Any(sv =>
                                    sv.AttributeDefinitionId == id && sv.NumberValue != null && sv.NumberValue <= max),
                                defId, af.MaxNumber.Value));
                        break;

                    case AttributeDataType.Text:
                        var textVals = af.Values;
                        AddCondition(Bind<int, string[]>(
                            (p, id, allowed) => p.SpecValues.Any(sv =>
                                sv.AttributeDefinitionId == id
                                && sv.TextValue != null
                                && allowed.Contains(sv.TextValue)),
                            defId, textVals));
                        break;
                }
            }
        }

        var rawDiscountNow = nowUtc ?? TimeProvider.System.GetUtcNow().UtcDateTime;
        var discountNow = new DateTime(rawDiscountNow.Year, rawDiscountNow.Month, rawDiscountNow.Day, rawDiscountNow.Hour, rawDiscountNow.Minute, 0, DateTimeKind.Utc);
        var sorts = criteria.Sort is ProductListSort preset ? PresetSorts(preset, discountNow) : query.Sorts;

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

    private static Expression<Func<Product, bool>> Bind<TArg1, TArg2>(
        Expression<Func<Product, TArg1, TArg2, bool>> template,
        TArg1 value1,
        TArg2 value2)
    {
        var body = new ReplaceExpressionVisitor(template.Parameters[1], Expression.Constant(value1, typeof(TArg1)))
            .Visit(template.Body)!;
        body = new ReplaceExpressionVisitor(template.Parameters[2], Expression.Constant(value2, typeof(TArg2)))
            .Visit(body)!;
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

    private static IReadOnlyList<ISortDefinition<Product>> PresetSorts(ProductListSort preset, DateTime discountNowUtc) => preset switch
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
        ProductListSort.PriceAsc => new ISortDefinition<Product>[]
        {
            new PresetSort((Expression<Func<Product, double>>)(p =>
                p.Variants
                    .Where(v => v.IsActive)
                    .SelectMany(v => v.Listings)
                    .Where(l => l.Status == SellerProductStatus.Active
                                && l.Seller != null
                                && l.Seller.Status == SellerStatus.Approved
                                && l.Seller.IsActive)
                    .Select(l => (double?)l.Price)
                    .Min() ?? double.MaxValue), false),
            new PresetSort((Expression<Func<Product, int>>)(p => p.ProductId), false)
        },
        ProductListSort.PriceDesc => new ISortDefinition<Product>[]
        {
            new PresetSort((Expression<Func<Product, double>>)(p =>
                p.Variants
                    .Where(v => v.IsActive)
                    .SelectMany(v => v.Listings)
                    .Where(l => l.Status == SellerProductStatus.Active
                                && l.Seller != null
                                && l.Seller.Status == SellerStatus.Approved
                                && l.Seller.IsActive)
                    .Select(l => (double?)l.Price)
                    .Min() ?? -1.0), true),
            new PresetSort((Expression<Func<Product, int>>)(p => p.ProductId), false)
        },
        ProductListSort.Discount => new ISortDefinition<Product>[]
        {
            new PresetSort((Expression<Func<Product, double>>)(p =>
                p.Variants
                    .Where(v => v.IsActive)
                    .SelectMany(v => v.Listings)
                    .Where(l => l.Status == SellerProductStatus.Active
                                && l.Seller != null
                                && l.Seller.Status == SellerStatus.Approved
                                && l.Seller.IsActive
                                && l.CompareAtPrice != null
                                && l.CompareAtPrice > l.Price
                                && (l.SaleStartsAtUtc == null || l.SaleStartsAtUtc <= discountNowUtc)
                                && (l.SaleEndsAtUtc == null || l.SaleEndsAtUtc >= discountNowUtc))
                    .Select(l => (double?)(((double)l.CompareAtPrice!.Value - (double)l.Price) / (double)l.CompareAtPrice.Value * 100.0))
                    .Max() ?? 0.0), true),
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
            entity.NormalizedSearchText = PersianTextNormalizer.BuildSearchText(entity.Name, entity.ShortDescription, entity.Description);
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
            if (entity == null || !entity.IsActive)
            {
                _logger.LogWarning("Product not found or inactive: {ProductId}", dto.ProductId);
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
            entity.NormalizedSearchText = PersianTextNormalizer.BuildSearchText(entity.Name, entity.ShortDescription, entity.Description);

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

            // Phase 17 (Batch 113): واریانت‌های محصول حذف‌شده نیز غیرفعال می‌شوند تا لیستینگ/هشدار جدید روی آن ثبت نشود.
            var variantRepo = _unitOfWork.Repository<ProductVariant>();
            if (variantRepo is not null)
            {
                var variants = await variantRepo.ListAsync(
                    new Spec<ProductVariant>()
                        .Where(v => v.ProductId == id && v.IsActive)
                        .AsTracking(),
                    cancellationToken);
                if (variants is not null)
                {
                    foreach (var v in variants)
                    {
                        v.IsActive = false;
                        variantRepo.Update(v);
                    }
                }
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

        ProductSubcategory? subcategory = null;
        if (dto.SubcategoryId.HasValue)
        {
            if (dto.SubcategoryId.Value <= 0)
                throw new BusinessException("زیردسته‌بندی نامعتبر است.", "INVALID_SUBCATEGORY");

            var subcategoryRepo = _unitOfWork.Repository<ProductSubcategory>();
            subcategory = await subcategoryRepo.GetByIdAsync(dto.SubcategoryId.Value, cancellationToken);
            if (subcategory is null)
            {
                var subcategoryExists = await subcategoryRepo.AnyAsync(x => x.SubcategoryId == dto.SubcategoryId.Value, cancellationToken);
                if (!subcategoryExists)
                    throw new NotFoundException("زیردسته‌بندی انتخاب‌شده وجود ندارد.", "SUBCATEGORY_NOT_FOUND");
            }
        }
        else if (!dto.CategoryId.HasValue || dto.CategoryId.Value <= 0)
        {
            throw new UnprocessableEntityException("دست‌کم یکی از دسته‌بندی یا زیردسته‌بندی باید انتخاب شود.", "VALIDATION_ERROR");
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
        {
            await HydrateCategoryPathsAsync(new[] { dto }, cancellationToken);
            await HydrateProductEnrichmentAsync(new[] { dto }, cancellationToken);
        }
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
        {
            await HydrateCategoryPathsAsync(new[] { dto }, cancellationToken);
            await HydrateProductEnrichmentAsync(new[] { dto }, cancellationToken);
        }
        return dto;
    }

    /// <summary>Phase 16 (Batch 97): محاسبهٔ فیلترهای جانبی (بازهٔ قیمت، برندها و ویژگی‌های فنی فیلترپذیر).</summary>
    public async Task<ProductFacetsDto> GetFacetsAsync(
        ProductListCriteria criteria,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyCollection<int>? expandedCategoryIds = criteria.CategoryId.HasValue
            ? await ResolveDescendantCategoryIdsAsync(criteria.CategoryId.Value, cancellationToken)
            : null;
        var resolvedAttrFilters = await ResolveAttributeFiltersAsync(criteria.Attrs, cancellationToken);
        var now = UtcNow;

        var contract = ApplyCriteria(new QueryContract<Product>(), criteria, expandedCategoryIds, resolvedAttrFilters, now);
        var spec = contract.ToSpec();
        spec.Where(p => p.IsActive);

        var matched = await _unitOfWork.Repository<Product>()
            .ListAsync(spec, p => new
            {
                p.ProductId,
                p.BrandId,
                BrandName = p.Brand != null ? p.Brand.Name : null,
                BrandSlug = p.Brand != null ? p.Brand.Slug : null,
                Listings = p.Variants
                    .Where(v => v.IsActive)
                    .SelectMany(v => v.Listings)
                    .Where(l => l.Status == SellerProductStatus.Active
                                && l.Seller != null
                                && l.Seller.Status == SellerStatus.Approved
                                && l.Seller.IsActive)
                    .Select(l => new
                    {
                        l.Price,
                        l.CompareAtPrice,
                        l.SaleStartsAtUtc,
                        l.SaleEndsAtUtc,
                        HasStock = l.Inventories.Any(inv => inv.IsActive && inv.Quantity > 0)
                    })
                    .ToList()
            }, cancellationToken);

        var facets = new ProductFacetsDto
        {
            TotalMatchingProducts = matched.Count
        };

        if (matched.Count == 0)
            return facets;

        var allPrices = new List<decimal>();
        foreach (var item in matched)
        {
            var prices = item.Listings.Select(l => l.Price).ToList();
            if (prices.Count > 0)
                allPrices.AddRange(prices);

            if (item.Listings.Any(l => l.HasStock))
                facets.InStockCount++;

            if (item.Listings.Any(l => IsActiveSale(l.Price, l.CompareAtPrice, l.SaleStartsAtUtc, l.SaleEndsAtUtc, now)))
                facets.OnSaleCount++;
        }

        if (allPrices.Count > 0)
        {
            facets.MinPrice = allPrices.Min();
            facets.MaxPrice = allPrices.Max();
        }

        facets.Brands = matched
            .Where(m => m.BrandId.HasValue && !string.IsNullOrEmpty(m.BrandName))
            .GroupBy(m => new { BrandId = m.BrandId!.Value, Name = m.BrandName!, Slug = m.BrandSlug ?? string.Empty })
            .Select(g => new BrandFacetDto
            {
                BrandId = g.Key.BrandId,
                Name = g.Key.Name,
                Slug = g.Key.Slug,
                Count = g.Count()
            })
            .OrderByDescending(b => b.Count)
            .ThenBy(b => b.Name)
            .ToList();

        var specRepo = _unitOfWork.Repository<ProductSpecValue>();
        if (specRepo is null)
            return facets;

        var productIds = matched.Select(m => m.ProductId).ToList();
        var specRows = await specRepo.ListAsync(
            new Spec<ProductSpecValue>()
                .Where(sv => productIds.Contains(sv.ProductId))
                .Include(sv => sv.AttributeDefinition)
                .Include(sv => sv.AttributeOption),
            cancellationToken);

        var filterableGroups = specRows
            .Where(sv => sv.AttributeDefinition is { IsActive: true, IsFilterable: true })
            .GroupBy(sv => sv.AttributeDefinitionId)
            .OrderBy(g => g.First().AttributeDefinition!.DisplayOrder)
            .ThenBy(g => g.First().AttributeDefinition!.DisplayName);

        foreach (var group in filterableGroups)
        {
            var def = group.First().AttributeDefinition!;
            var attrFacet = new AttributeFacetDto
            {
                AttributeDefinitionId = def.AttributeDefinitionId,
                Code = def.Code,
                DisplayName = def.DisplayName,
                DataType = def.DataType,
                Unit = def.Unit
            };

            switch (def.DataType)
            {
                case AttributeDataType.Select:
                case AttributeDataType.MultiSelect:
                case AttributeDataType.ColorSwatch:
                    attrFacet.Options = group
                        .Where(r => r.AttributeOption is { IsActive: true } && r.AttributeOptionId.HasValue)
                        .GroupBy(r => r.AttributeOptionId!.Value)
                        .Select(og =>
                        {
                            var opt = og.First().AttributeOption!;
                            return new AttributeOptionFacetDto
                            {
                                AttributeOptionId = opt.AttributeOptionId,
                                Value = opt.Value,
                                DisplayLabel = opt.DisplayLabel,
                                ColorHex = opt.ColorHex,
                                Count = og.Select(x => x.ProductId).Distinct().Count()
                            };
                        })
                        .OrderByDescending(o => o.Count)
                        .ThenBy(o => o.DisplayLabel)
                        .ToList();
                    break;

                case AttributeDataType.Number:
                    var numbers = group.Where(r => r.NumberValue.HasValue).Select(r => r.NumberValue!.Value).ToList();
                    if (numbers.Count > 0)
                    {
                        attrFacet.MinNumber = numbers.Min();
                        attrFacet.MaxNumber = numbers.Max();
                    }
                    break;

                case AttributeDataType.Boolean:
                    attrFacet.TrueCount = group.Where(r => r.BoolValue == true).Select(r => r.ProductId).Distinct().Count();
                    attrFacet.FalseCount = group.Where(r => r.BoolValue == false).Select(r => r.ProductId).Distinct().Count();
                    break;
            }

            facets.Attributes.Add(attrFacet);
        }

        return facets;
    }

    private async Task<IReadOnlyList<ResolvedAttrFilter>> ResolveAttributeFiltersAsync(
        string? attrsQuery,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(attrsQuery))
            return Array.Empty<ResolvedAttrFilter>();

        var parsed = new List<(string Code, string[] Values)>();
        foreach (var clause in attrsQuery.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var colon = clause.IndexOf(':');
            if (colon <= 0 || colon >= clause.Length - 1)
                continue;

            var code = clause[..colon].Trim().ToLowerInvariant();
            var vals = clause[(colon + 1)..]
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (vals.Length > 0)
                parsed.Add((code, vals));
        }

        if (parsed.Count == 0)
            return Array.Empty<ResolvedAttrFilter>();

        var defRepo = _unitOfWork.Repository<AttributeDefinition>();
        if (defRepo is null)
            return Array.Empty<ResolvedAttrFilter>();

        var codes = parsed.Select(p => p.Code).Distinct().ToList();
        var defs = (await defRepo.ListAsync(
            new Spec<AttributeDefinition>().Where(a => codes.Contains(a.Code) && a.IsActive),
            cancellationToken))
            .ToDictionary(a => a.Code, StringComparer.OrdinalIgnoreCase);

        var result = new List<ResolvedAttrFilter>(parsed.Count);
        foreach (var (code, vals) in parsed)
        {
            if (!defs.TryGetValue(code, out var def))
            {
                result.Add(new ResolvedAttrFilter(0, AttributeDataType.Text, vals, null, null, null, Unmatched: true));
                continue;
            }

            switch (def.DataType)
            {
                case AttributeDataType.Boolean:
                    if (bool.TryParse(vals[0], out var b))
                        result.Add(new ResolvedAttrFilter(def.AttributeDefinitionId, def.DataType, vals, b, null, null, false));
                    else
                        result.Add(new ResolvedAttrFilter(def.AttributeDefinitionId, def.DataType, vals, null, null, null, Unmatched: true));
                    break;

                case AttributeDataType.Number:
                    var raw = vals[0];
                    decimal? min = null;
                    decimal? max = null;
                    var ok = false;
                    if (raw.Contains("..", StringComparison.Ordinal))
                    {
                        var parts = raw.Split("..", 2);
                        var leftOk = string.IsNullOrWhiteSpace(parts[0]) || decimal.TryParse(parts[0], NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedMin) && (min = parsedMin).HasValue;
                        var rightOk = string.IsNullOrWhiteSpace(parts[1]) || decimal.TryParse(parts[1], NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedMax) && (max = parsedMax).HasValue;
                        ok = leftOk && rightOk && (min.HasValue || max.HasValue);
                    }
                    else if (decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var exact))
                    {
                        min = exact;
                        max = exact;
                        ok = true;
                    }

                    result.Add(new ResolvedAttrFilter(def.AttributeDefinitionId, def.DataType, vals, null, min, max, Unmatched: !ok));
                    break;

                default:
                    result.Add(new ResolvedAttrFilter(def.AttributeDefinitionId, def.DataType, vals, null, null, null, false));
                    break;
            }
        }

        return result;
    }

    private async Task HydrateProductEnrichmentAsync(IEnumerable<ProductDto> products, CancellationToken cancellationToken)
    {
        var list = products.ToList();
        if (list.Count == 0)
            return;

        var now = UtcNow;
        foreach (var product in list)
        {
            decimal? minCompareAt = null;
            int? maxDiscount = null;

            foreach (var variant in product.Variants)
            {
                foreach (var listing in variant.Listings)
                {
                    if (IsActiveSale(listing.Price, listing.CompareAtPrice, listing.SaleStartsAtUtc, listing.SaleEndsAtUtc, now))
                    {
                        var pct = ComputeDiscountPercent(listing.Price, listing.CompareAtPrice!.Value);
                        listing.DiscountPercent = pct;
                        if (!maxDiscount.HasValue || pct > maxDiscount.Value)
                            maxDiscount = pct;
                        if (product.MinPrice.HasValue && listing.Price == product.MinPrice.Value)
                            minCompareAt = listing.CompareAtPrice;
                    }
                    else
                    {
                        listing.DiscountPercent = null;
                    }
                }
            }

            product.MinCompareAtPrice = minCompareAt;
            product.MaxDiscountPercent = maxDiscount;
        }

        var specRepo = _unitOfWork.Repository<ProductSpecValue>();
        if (specRepo is null)
            return;

        var productIds = list.Select(p => p.ProductId).Distinct().ToList();
        var specRows = await specRepo.ListAsync(
            new Spec<ProductSpecValue>()
                .Where(sv => productIds.Contains(sv.ProductId))
                .Include(sv => sv.AttributeDefinition)
                .Include(sv => sv.AttributeOption),
            cancellationToken);

        var byProduct = specRows.GroupBy(r => r.ProductId).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var product in list)
        {
            if (!byProduct.TryGetValue(product.ProductId, out var rows))
                continue;

            product.Specs = rows
                .OrderBy(r => r.AttributeDefinition?.DisplayOrder ?? 0)
                .ThenBy(r => r.AttributeDefinition?.DisplayName)
                .Select(r => new ProductSpecValueDto
                {
                    ProductSpecValueId = r.ProductSpecValueId,
                    ProductId = r.ProductId,
                    AttributeDefinitionId = r.AttributeDefinitionId,
                    Code = r.AttributeDefinition?.Code ?? string.Empty,
                    DisplayName = r.AttributeDefinition?.DisplayName ?? string.Empty,
                    DataType = r.AttributeDefinition?.DataType ?? AttributeDataType.Text,
                    Unit = r.AttributeDefinition?.Unit,
                    AttributeOptionId = r.AttributeOptionId,
                    OptionValue = r.AttributeOption?.Value,
                    OptionLabel = r.AttributeOption?.DisplayLabel,
                    ColorHex = r.AttributeOption?.ColorHex,
                    TextValue = r.TextValue,
                    NumberValue = r.NumberValue,
                    BoolValue = r.BoolValue
                })
                .ToList();
        }

        var tagLinkRepo = _unitOfWork.Repository<ProductTagLink>();
        if (tagLinkRepo is not null)
        {
            var tagRows = await tagLinkRepo.ListAsync(
                new Spec<ProductTagLink>()
                    .Where(tl => productIds.Contains(tl.ProductId))
                    .Include(tl => tl.Tag),
                cancellationToken);

            var tagsByProduct = tagRows
                .Where(tl => tl.Tag is { IsActive: true })
                .GroupBy(tl => tl.ProductId)
                .ToDictionary(g => g.Key, g => g
                    .OrderBy(x => x.Tag.Name)
                    .Select(x => new ProductTagDto
                    {
                        ProductTagId = x.Tag.ProductTagId,
                        Name = x.Tag.Name,
                        Slug = x.Tag.Slug,
                        ColorHex = x.Tag.ColorHex,
                        IsActive = x.Tag.IsActive
                    })
                    .ToList());

            foreach (var product in list)
            {
                if (tagsByProduct.TryGetValue(product.ProductId, out var tags))
                    product.Tags = tags;
            }
        }
    }

    private static bool IsActiveSale(decimal price, decimal? compareAtPrice, DateTime? startsAtUtc, DateTime? endsAtUtc, DateTime nowUtc)
        => compareAtPrice.HasValue
           && compareAtPrice.Value > price
           && (!startsAtUtc.HasValue || startsAtUtc.Value <= nowUtc)
           && (!endsAtUtc.HasValue || endsAtUtc.Value >= nowUtc);

    private static int ComputeDiscountPercent(decimal price, decimal compareAtPrice)
        => Math.Clamp((int)Math.Round((double)((compareAtPrice - price) / compareAtPrice * 100m)), 1, 99);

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
            IsActive = dto.IsActive,
            WeightGrams = dto.WeightGrams,
            LengthCm = dto.LengthCm,
            WidthCm = dto.WidthCm,
            HeightCm = dto.HeightCm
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

        var variant = await _unitOfWork.Repository<ProductVariant>().GetByIdAsync(variantId, cancellationToken);
        if (variant == null)
            return null;

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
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
            variant.WeightGrams = dto.WeightGrams;
            variant.LengthCm = dto.LengthCm;
            variant.WidthCm = dto.WidthCm;
            variant.HeightCm = dto.HeightCm;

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

    public async Task<bool> DeleteVariantAsync(int productId, int variantId, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("Deleting variant {VariantId} for product {ProductId}", variantId, productId);

        // Phase 17 (Batch 113): بررسی وجود و تعلق واریانت به محصول پیش از بازکردن تراکنش (رفع نشت تراکنش و حذف بین‌محصولی).
        var variant = await _unitOfWork.Repository<ProductVariant>().FirstOrDefaultAsync(
            new Spec<ProductVariant>().Where(v => v.VariantId == variantId && v.ProductId == productId).AsTracking(),
            cancellationToken);
        if (variant == null)
            return false;

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        try
        {
            // Check for active listings (SellerProduct) referencing this variant
            var listingRepo = _unitOfWork.Repository<SellerProduct>();
            var hasActiveListings = listingRepo is not null
                && await listingRepo.AnyAsync(l => l.VariantId == variantId && l.Status == SellerProductStatus.Active, cancellationToken);

            if (hasActiveListings)
            {
                _logger.LogWarning("Cannot delete variant {VariantId} - has active listings", variantId);
                throw new ConflictException(
                    "این واریانت پیشنهاد فروش فعال دارد و قابل حذف نیست. ابتدا پیشنهادهای فروش را غیرفعال کنید.",
                    "VARIANT_HAS_ACTIVE_LISTINGS");
            }

            var listings = listingRepo is not null
                ? await listingRepo.ListAsync(new Spec<SellerProduct>().Where(l => l.VariantId == variantId), cancellationToken)
                : (IReadOnlyList<SellerProduct>)Array.Empty<SellerProduct>();

            var listingIdsList = listings.Select(l => l.ListingId).ToList();

            var orderItemRepo = _unitOfWork.Repository<OrderItem>();
            var hasOrderItems = orderItemRepo is not null
                && await orderItemRepo.AnyAsync(
                    oi => oi.VariantId == variantId || (listingIdsList.Count > 0 && listingIdsList.Contains(oi.ListingId)),
                    cancellationToken);

            if (hasOrderItems)
            {
                _logger.LogWarning("Cannot delete variant {VariantId} - has order items", variantId);
                throw new ConflictException(
                    "این واریانت دارای سفارش ثبت‌شده است و قابل حذف نیست.",
                    "VARIANT_HAS_ORDERS");
            }

            if (listings.Count > 0)
            {
                _logger.LogWarning("Cannot delete variant {VariantId} - has {Count} listings", variantId, listings.Count);
                throw new ConflictException(
                    "این واریانت دارای پیشنهاد فروش (حتی غیرفعال) است و قابل حذف فیزیکی نیست؛ آن را غیرفعال کنید.",
                    "VARIANT_HAS_LISTINGS");
            }

            var imageRepo = _unitOfWork.Repository<ProductImage>();
            if (imageRepo is not null && await imageRepo.AnyAsync(i => i.VariantId == variantId, cancellationToken))
                throw new ConflictException("این واریانت دارای تصویر متصل است و قابل حذف نیست.", "VARIANT_HAS_IMAGES");

            var cartItemRepo = _unitOfWork.Repository<CartItem>();
            if (cartItemRepo is not null && await cartItemRepo.AnyAsync(ci => ci.VariantId == variantId, cancellationToken))
                throw new ConflictException("این واریانت در سبد خرید مشتریان قرار دارد و قابل حذف نیست.", "VARIANT_IN_CARTS");

            var stockAlertRepo = _unitOfWork.Repository<StockAlertSubscription>();
            if (stockAlertRepo is not null
                && await stockAlertRepo.AnyAsync(s => s.VariantId == variantId && s.NotifiedAtUtc == null, cancellationToken))
            {
                throw new ConflictException("برای این واریانت اشتراک فعال اطلاع‌رسانی موجودی ثبت شده و قابل حذف نیست.", "VARIANT_HAS_STOCK_ALERTS");
            }

            var product = await _unitOfWork.Repository<Product>().GetByIdAsync(productId, cancellationToken);
            if (product is { IsActive: true } && variant.IsActive)
            {
                var otherActiveCount = await _unitOfWork.Repository<ProductVariant>().CountAsync(
                    new Spec<ProductVariant>().Where(v => v.ProductId == productId && v.IsActive && v.VariantId != variantId),
                    cancellationToken);
                if (otherActiveCount == 0)
                    throw new ConflictException(
                        "محصول فعال باید حداقل یک واریانت فعال داشته باشد.",
                        "PRODUCT_REQUIRES_VARIANT");
            }

            // Delete attribute values first
            var attrValueRepo = _unitOfWork.Repository<ProductAttributeValue>();
            if (attrValueRepo is not null)
            {
                var attrValues = await attrValueRepo.ListAsync(
                    new Spec<ProductAttributeValue>().Where(v => v.VariantId == variantId).AsTracking(),
                    cancellationToken);

                foreach (var av in attrValues)
                    attrValueRepo.Delete(av);
            }

            // Delete the variant
            _unitOfWork.Repository<ProductVariant>().Delete(variant);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            if (_cacheService is not null)
            {
                await _cacheService.RemoveAsync($"products:{productId}", cancellationToken);
                await _cacheService.SetAsync("products:version", Guid.NewGuid().ToString("N"), TimeSpan.FromDays(7), cancellationToken);
            }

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

        var now = UtcNow;
        dto.Listings = listings
            .Select(l => new VariantListingDto
            {
                ListingId = l.ListingId,
                SellerId = l.SellerId,
                SellerStoreName = l.Seller?.StoreName ?? string.Empty,
                Price = l.Price,
                CompareAtPrice = l.CompareAtPrice,
                DiscountPercent = IsActiveSale(l.Price, l.CompareAtPrice, l.SaleStartsAtUtc, l.SaleEndsAtUtc, now)
                    ? ComputeDiscountPercent(l.Price, l.CompareAtPrice!.Value)
                    : null,
                SaleStartsAtUtc = l.SaleStartsAtUtc,
                SaleEndsAtUtc = l.SaleEndsAtUtc,
                AvailableQuantity = l.Inventories.Where(inv => inv.IsActive).Sum(inv => inv.Quantity)
            })
            .Where(l => l.AvailableQuantity > 0)
            .OrderBy(l => l.Price)
            .ToList();

        return dto;
    }

    #endregion
}