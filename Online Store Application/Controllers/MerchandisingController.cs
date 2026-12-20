using Application.Entities;
using Asp.Versioning;
using BusinessLogic.DTOs.Merchandising;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Phase 17 (Batch 101) — کالکشن‌ها/کمپین‌های فروش، برچسب‌های محصول و پیشنهاد کالاهای مرتبط/مکمل/جانبی.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
public class MerchandisingController : ControllerBase
{
    private readonly IMerchandisingService _merchandising;

    public MerchandisingController(IMerchandisingService merchandising)
    {
        _merchandising = merchandising;
    }

    // ================= Collections / Campaigns =================

    /// <summary>فهرست کالکشن‌ها و کمپین‌های فعال در بازهٔ زمانی جاری.</summary>
    [HttpGet("collections")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<ProductCollectionDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ProductCollectionDto>>> GetPublicCollections(CancellationToken cancellationToken)
        => Ok(await _merchandising.GetPublicCollectionsAsync(cancellationToken));

    /// <summary>فهرست کامل تمام کالکشن‌ها (شامل غیرفعال و زمان‌بندی‌شده) برای پنل ادمین.</summary>
    [HttpGet("admin/collections")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(IReadOnlyList<ProductCollectionDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ProductCollectionDto>>> GetAllCollections(CancellationToken cancellationToken)
        => Ok(await _merchandising.GetAllCollectionsAsync(cancellationToken));

    /// <summary>دریافت جزئیات و فهرست صفحه‌بندی‌شدهٔ محصولات یک کالکشن بر اساس اسلاگ.</summary>
    [HttpGet("collections/{slug}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ProductCollectionDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductCollectionDetailDto>> GetCollectionBySlug(
        string slug,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var result = await _merchandising.GetCollectionBySlugAsync(slug, pageNumber, pageSize, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>ایجاد کالکشن یا کمپین فروش جدید.</summary>
    [HttpPost("collections")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(ProductCollectionDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProductCollectionDto>> CreateCollection(
        [FromBody] UpsertProductCollectionDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _merchandising.CreateCollectionAsync(dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    /// <summary>ویرایش مشخصات و زمان‌بندی کالکشن.</summary>
    [HttpPut("collections/{id:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(ProductCollectionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProductCollectionDto>> UpdateCollection(
        int id,
        [FromBody] UpsertProductCollectionDto dto,
        CancellationToken cancellationToken)
    {
        var updated = await _merchandising.UpdateCollectionAsync(id, dto, cancellationToken);
        return updated is null ? NotFound() : Ok(updated);
    }

    /// <summary>حذف کالکشن.</summary>
    [HttpDelete("collections/{id:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteCollection(int id, CancellationToken cancellationToken)
        => await _merchandising.DeleteCollectionAsync(id, cancellationToken) ? NoContent() : NotFound();

    /// <summary>تنظیم فهرست مرتب‌شدهٔ محصولات یک کالکشن.</summary>
    [HttpPut("collections/{id:int}/products")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(ProductCollectionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProductCollectionDto>> SetCollectionProducts(
        int id,
        [FromBody] SetCollectionProductsDto dto,
        CancellationToken cancellationToken)
    {
        var updated = await _merchandising.SetCollectionProductsAsync(id, dto, cancellationToken);
        return updated is null ? NotFound() : Ok(updated);
    }

    // ================= Product Tags =================

    /// <summary>فهرست تمام برچسب‌های فعال فروشگاه.</summary>
    [HttpGet("tags")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<ProductTagDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ProductTagDto>>> GetAllTags(CancellationToken cancellationToken)
        => Ok(await _merchandising.GetAllTagsAsync(cancellationToken));

    /// <summary>ایجاد برچسب جدید (مثلاً «جدید»، «تولید ایران»، «پرفروش»).</summary>
    [HttpPost("tags")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(ProductTagDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProductTagDto>> CreateTag(
        [FromBody] CreateProductTagDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _merchandising.CreateTagAsync(dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    /// <summary>حذف برچسب.</summary>
    [HttpDelete("tags/{id:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteTag(int id, CancellationToken cancellationToken)
        => await _merchandising.DeleteTagAsync(id, cancellationToken) ? NoContent() : NotFound();

    /// <summary>تنظیم برچسب‌های یک محصول.</summary>
    [HttpPut("products/{productId:int}/tags")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(IReadOnlyList<ProductTagDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<IReadOnlyList<ProductTagDto>>> SetProductTags(
        int productId,
        [FromBody] SetProductTagsDto dto,
        CancellationToken cancellationToken)
        => Ok(await _merchandising.SetProductTagsAsync(productId, dto, cancellationToken));

    // ================= Related / Cross-Sell / Accessories =================

    /// <summary>دریافت محصولات مرتبط، مکمل (CrossSell)، ارتقا (UpSell) یا لوازم جانبی یک محصول (با تکمیل خودکار هم‌دسته).</summary>
    [HttpGet("products/{productId:int}/related")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<RelatedProductItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<RelatedProductItemDto>>> GetRelatedProducts(
        int productId,
        [FromQuery] ProductRelationType? type = null,
        [FromQuery] int limit = 8,
        CancellationToken cancellationToken = default)
        => Ok(await _merchandising.GetRelatedProductsAsync(productId, type, limit, cancellationToken));

    /// <summary>تنظیم ارتباط‌های دستی یک محصول با سایر محصولات.</summary>
    [HttpPut("products/{productId:int}/related")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(IReadOnlyList<RelatedProductItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<IReadOnlyList<RelatedProductItemDto>>> SetProductRelations(
        int productId,
        [FromBody] SetProductRelationsDto dto,
        CancellationToken cancellationToken)
        => Ok(await _merchandising.SetProductRelationsAsync(productId, dto, cancellationToken));
}