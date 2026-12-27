using Application.Common.Queries;
using Application.Entities;
using Application.Exceptions;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using BusinessLogic.Specifications.Products;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Online_Store_Application.Extensions;

namespace Online_Store_Application.Controllers;

using Asp.Versioning;

[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/[controller]")]
public class ProductsController : ControllerBase
{
    private readonly IProductService _productService;
    private readonly IStoreSettingsService _storeSettingsService;
    private readonly IAuthorizationService _authorizationService;

    private static readonly QueryParseContext<Product> QueryContext = new()
    {
        AllowedFields = new HashSet<string>(ProductQueryConfig.AllowedFields),
        MaxPageSize = 100,
        CaseInsensitive = true
    };

    public ProductsController(
        IProductService productService,
        IStoreSettingsService storeSettingsService,
        IAuthorizationService authorizationService)
    {
        _productService = productService;
        _storeSettingsService = storeSettingsService;
        _authorizationService = authorizationService;
    }

    // ================= GET ALL =================
    /// <summary>جستجو و دریافت فهرست محصولات با فیلتر، مرتب‌سازی و صفحه‌بندی.</summary>
    /// <remarks>
    /// F-04/F-23: کش خروجی ندارد؛ query آزاد است و هر ترکیب تصادفی یک ورودی جدید می‌ساخت.
    /// کش داده در ProductService با کلید هش‌شده و نسخه‌دار انجام می‌شود.
    ///
    /// Batch 6 (F-15): محصولات غیرفعال (حذف‌شده) به‌طور پیش‌فرض برنمی‌گردند.
    /// <c>includeInactive=true</c> فقط برای دارندهٔ مجوز catalog.products.write اثر دارد
    /// و برای بقیه بی‌صدا نادیده گرفته می‌شود.
    ///
    /// Batch 60 (F-24، API-10): پارامترهای نوع‌دار <c>q</c>، <c>categoryId</c>، <c>subcategoryId</c>، <c>brandId</c>،
    /// <c>inStock</c> و <c>sort=newest|rating|name</c>. همهٔ شرط‌ها (نوع‌دار، <c>filter</c>، فقط‌فعال) با AND ترکیب می‌شوند.
    /// <c>filter</c> با توکن اضافه یا ناقص کامل رد می‌شود (400 INVALID_QUERY) و هرگز نیمه‌کاره اعمال نمی‌شود.
    /// مقدار نامعتبر پارامتر نوع‌دار یا <c>sort</c> ناشناخته ← 422 VALIDATION_ERROR. دستور زبان: <c>docs/api-query-syntax.md</c>.
    /// </remarks>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PagedResult<ProductDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResult<ProductDto>>> GetProducts(
        [FromQuery] ProductListQueryDto query,
        CancellationToken cancellationToken = default)
    {
        // مرتب‌سازی آماده (newest|rating|name) از مسیر نوع‌دار می‌رود؛ هر مقدار دیگر زبان کوچک است
        // که اعتبارسنج پیش‌تر درستی‌اش را بررسی کرده است.
        var sortPreset = ProductListCriteria.ParseSortPreset(query.Sort);

        var parseResult = StringQueryParser.TryParse<Product>(
            query.Filter,
            sortPreset is null ? query.Sort : null,
            QueryContext,
            page: query.PageNumber,
            size: query.PageSize);

        if (!parseResult.Success)
        {
            return QueryProblem.Create(HttpContext, "Invalid query syntax", parseResult.Errors);
        }

        var normalized = QueryPolicy.Normalize(
            parseResult.Value!,
            QueryContext);

        var validation = QueryPolicy.Validate(
            normalized,
            QueryContext);

        if (!validation.Success)
        {
            return QueryProblem.Create(HttpContext, "Invalid query values", validation.Errors);
        }

        var canSeeInactive = query.IncludeInactive
            && (await _authorizationService.AuthorizeAsync(User, "CanManageCatalog")).Succeeded;

        var criteria = new ProductListCriteria
        {
            Q = query.Q,
            CategoryId = query.CategoryId,
            SubcategoryId = query.SubcategoryId,
            BrandId = query.BrandId,
            InStock = query.InStock,
            MinPrice = query.MinPrice,
            MaxPrice = query.MaxPrice,
            HasDiscount = query.HasDiscount,
            Attrs = query.Attrs,
            Tag = query.Tag,
            Sort = sortPreset
        };

        var result = await _productService.GetByQueryAsync(validation.Value!, criteria, canSeeInactive, cancellationToken);
        return Ok(result);
    }

    // ================= GET FACETS =================
    /// <summary>Phase 16 (Batch 97): محاسبهٔ فیلترهای جانبی (بازهٔ قیمت، برندها و ویژگی‌های فنی) برای فروشگاه.</summary>
    [HttpGet("facets")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ProductFacetsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProductFacetsDto>> GetProductFacets(
        [FromQuery] ProductListQueryDto query,
        CancellationToken cancellationToken = default)
    {
        var criteria = new ProductListCriteria
        {
            Q = query.Q,
            CategoryId = query.CategoryId,
            SubcategoryId = query.SubcategoryId,
            BrandId = query.BrandId,
            InStock = query.InStock,
            MinPrice = query.MinPrice,
            MaxPrice = query.MaxPrice,
            HasDiscount = query.HasDiscount,
            Attrs = query.Attrs,
            Tag = query.Tag
        };

        return Ok(await _productService.GetFacetsAsync(criteria, cancellationToken));
    }

    // ================= GET BY SLUG =================
    /// <summary>Batch 61: دریافت محصول فعال بر اساس شناسهٔ یکتای سئو.</summary>
    [HttpGet("by-slug/{slug}")]
    [AllowAnonymous]
    [OutputCache(PolicyName = OutputCachePolicies.ProductDetail)]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDto>> GetProductBySlug(string slug, CancellationToken cancellationToken)
    {
        var product = await _productService.GetBySlugAsync(slug, cancellationToken);

        if (product is null)
            return NotFound();

        return Ok(product);
    }

    // ================= GET BY ID =================
    /// <summary>دریافت مشخصات کامل یک محصول بر اساس شناسه.</summary>
    [HttpGet("{id:int}")]
    [AllowAnonymous]
    [OutputCache(PolicyName = OutputCachePolicies.ProductDetail)]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductDto>> GetProduct(int id, CancellationToken cancellationToken)
    {
        var product = await _productService.GetByIdAsync(id, cancellationToken);

        if (product is null)
            return NotFound();

        return Ok(product);
    }

    // ================= CREATE =================
    /// <summary>ایجاد محصول جدید در کاتالوگ.</summary>
    [HttpPost]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProductDto>> CreateProduct(
        CreateProductDto dto,
        CancellationToken cancellationToken)
    {
        // Batch 68: خطاهای دامنه در ExceptionHandlingMiddleware به ProblemDetails با code نگاشت می‌شوند.
        var created = await _productService.CreateAsync(dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);

        return CreatedAtAction(
            nameof(GetProduct),
            new { id = created.ProductId },
            created);
    }

    // ================= UPDATE =================
    /// <summary>ویرایش مشخصات محصول.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(ProductDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProductDto>> UpdateProduct(
        int id,
        UpdateProductDto dto,
        CancellationToken cancellationToken)
    {
        if (id != dto.ProductId)
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = "ID mismatch",
                Instance = HttpContext.Request.Path
            });

        // Batch 68: خطاهای دامنه در ExceptionHandlingMiddleware به ProblemDetails با code نگاشت می‌شوند.
        var updated = await _productService.UpdateAsync(dto, cancellationToken);

        if (updated is null)
            return NotFound();

        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return Ok(updated);
    }

    // ================= DELETE =================
    /// <summary>حذف نرم محصول.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteProduct(int id, CancellationToken cancellationToken)
    {
        var success = await _productService.DeleteAsync(id, cancellationToken);

        if (!success)
            return NotFound();

        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return NoContent();
    }

    // ================= Phase 6: Variants & Attributes =================

    /// <summary>دریافت تنوع‌های یک محصول.</summary>
    [HttpGet("{id:int}/variants")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IEnumerable<ProductVariantDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<ProductVariantDto>>> GetVariants(int id, CancellationToken cancellationToken)
        => Ok(await _productService.GetVariantsAsync(id, cancellationToken));

    /// <summary>
    /// ساخت واریانت جدید. برای هر محصول باید حداقل یک واریانت وجود داشته باشد،
    /// چون فروشنده فقط می‌تواند روی واریانت پیشنهاد فروش بسازد.
    /// </summary>
    [HttpPost("{id:int}/variants")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(ProductVariantDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProductVariantDto>> CreateVariant(
        int id,
        [FromBody] CreateProductVariantDto dto,
        CancellationToken cancellationToken)
    {
        dto.ProductId = id;
        var created = await _productService.CreateVariantAsync(dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return CreatedAtAction(nameof(GetVariants), new { id }, created);
    }

    /// <summary>دریافت مشخصات ویژگی‌های محصول.</summary>
    [HttpGet("{id:int}/attributes")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IEnumerable<VariantAttributeDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<VariantAttributeDto>>> GetAttributes(
        int id,
        CancellationToken cancellationToken)
        => Ok(await _productService.GetAttributesAsync(id, cancellationToken));

    /// <summary>ایجاد مشخصه یا ویژگی جدید برای محصول.</summary>
    [HttpPost("{id:int}/attributes")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(VariantAttributeDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<VariantAttributeDto>> CreateAttribute(
        int id,
        [FromBody] CreateProductAttributeDto dto,
        CancellationToken cancellationToken)
    {
        dto.ProductId = id;
        var created = await _productService.CreateAttributeAsync(dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return CreatedAtAction(nameof(GetAttributes), new { id }, created);
    }

    /// <summary>ویرایش واریانت محصول.</summary>
    [HttpPut("{id:int}/variants/{variantId:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> UpdateVariant(
        int id,
        int variantId,
        [FromBody] UpdateProductVariantDto dto,
        CancellationToken cancellationToken)
    {
        var updated = await _productService.UpdateVariantAsync(variantId, dto, cancellationToken);
        if (updated is null)
            return NotFound();

        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return NoContent();
    }

    /// <summary>حذف واریانت محصول.</summary>
    [HttpDelete("{id:int}/variants/{variantId:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult> DeleteVariant(
        int id,
        int variantId,
        CancellationToken cancellationToken)
    {
        var success = await _productService.DeleteVariantAsync(id, variantId, cancellationToken);
        if (!success)
            return NotFound();

        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Phase 16 (Batch 94) — ثبت یا ویرایش سریع قیمت و موجودی یک واریانت روی فروشندهٔ رسمی فروشگاه.
    /// در حالت تک‌فروشنده (SingleVendor) بدون نیاز به ساخت فروشنده یا KYC، کالا بلافاصله قابل خرید می‌شود.
    /// </summary>
    [HttpPut("{productId:int}/variants/{variantId:int}/offer")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(StoreOfferDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<StoreOfferDto>> UpsertStoreOffer(
        int productId,
        int variantId,
        [FromBody] UpsertStoreOfferDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _storeSettingsService.UpsertStoreOfferAsync(productId, variantId, dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return Ok(result);
    }
}