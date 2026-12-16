using Asp.Versioning;
using BusinessLogic.DTOs.Catalog;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Phase 16 (Batch 96) — مدیریت ویژگی‌های سراسری، قالب ویژگی‌های دسته‌بندی (با ارث‌بری در درخت)،
/// مشخصات فنی محصول و پریست‌های صنفی (پوشاک، ابزارآلات و ...).
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
public class AttributesController : ControllerBase
{
    private readonly IAttributeTemplateService _attributeService;

    public AttributesController(IAttributeTemplateService attributeService)
    {
        _attributeService = attributeService;
    }

    // ================= Global Attribute Definitions =================

    /// <summary>فهرست تمام تعریف‌های فعال ویژگی‌ها (قابل فیلتر بر اساس محور تنوع یا فیلترپذیری).</summary>
    [HttpGet("attributes")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<AttributeDefinitionDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AttributeDefinitionDto>>> GetAll(
        [FromQuery] bool? isVariantAxis,
        [FromQuery] bool? isFilterable,
        CancellationToken cancellationToken)
        => Ok(await _attributeService.GetAllDefinitionsAsync(isVariantAxis, isFilterable, cancellationToken));

    /// <summary>دریافت یک تعریف ویژگی به همراه گزینه‌های آن.</summary>
    [HttpGet("attributes/{id:int}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AttributeDefinitionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AttributeDefinitionDto>> GetById(int id, CancellationToken cancellationToken)
    {
        var result = await _attributeService.GetDefinitionByIdAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>ایجاد تعریف ویژگی جدید (همراه با گزینه‌های اولیه در صورت ارسال).</summary>
    [HttpPost("attributes")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(AttributeDefinitionDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AttributeDefinitionDto>> Create(
        [FromBody] CreateAttributeDefinitionDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _attributeService.CreateDefinitionAsync(dto, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.AttributeDefinitionId }, created);
    }

    /// <summary>ویرایش تعریف ویژگی.</summary>
    [HttpPut("attributes/{id:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(AttributeDefinitionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AttributeDefinitionDto>> Update(
        int id,
        [FromBody] UpdateAttributeDefinitionDto dto,
        CancellationToken cancellationToken)
    {
        var updated = await _attributeService.UpdateDefinitionAsync(id, dto, cancellationToken);
        return updated is null ? NotFound() : Ok(updated);
    }

    /// <summary>حذف تعریف ویژگی (در صورت عدم استفاده در دسته یا مشخصات محصول).</summary>
    [HttpDelete("attributes/{id:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var deleted = await _attributeService.DeleteDefinitionAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    /// <summary>افزودن گزینهٔ جدید به یک ویژگی انتخابی یا رنگی.</summary>
    [HttpPost("attributes/{id:int}/options")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(AttributeOptionDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AttributeOptionDto>> AddOption(
        int id,
        [FromBody] CreateAttributeOptionDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _attributeService.AddOptionAsync(id, dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    /// <summary>حذف یک گزینه از ویژگی.</summary>
    [HttpDelete("attributes/{id:int}/options/{optionId:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult> DeleteOption(int id, int optionId, CancellationToken cancellationToken)
    {
        var deleted = await _attributeService.DeleteOptionAsync(id, optionId, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    // ================= Category Attribute Templates =================

    /// <summary>دریافت ویژگی‌های یک دسته‌بندی (شامل ویژگی‌های ارث‌بری‌شده از والدها).</summary>
    [HttpGet("categories/{categoryId:int}/attributes")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<CategoryAttributeDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<CategoryAttributeDto>>> GetCategoryAttributes(
        int categoryId,
        [FromQuery] bool includeInherited = true,
        CancellationToken cancellationToken = default)
        => Ok(await _attributeService.GetCategoryAttributesAsync(categoryId, includeInherited, cancellationToken));

    /// <summary>اتصال یک ویژگی به دسته‌بندی (یا به‌روزرسانی تنظیمات ارث‌بری و اجباری بودن آن).</summary>
    [HttpPost("categories/{categoryId:int}/attributes")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(CategoryAttributeDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<CategoryAttributeDto>> AssignCategoryAttribute(
        int categoryId,
        [FromBody] AssignCategoryAttributeDto dto,
        CancellationToken cancellationToken)
        => Ok(await _attributeService.AssignCategoryAttributeAsync(categoryId, dto, cancellationToken));

    /// <summary>حذف اتصال ویژگی از دسته‌بندی.</summary>
    [HttpDelete("categories/{categoryId:int}/attributes/{attributeDefinitionId:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RemoveCategoryAttribute(
        int categoryId,
        int attributeDefinitionId,
        CancellationToken cancellationToken)
    {
        var removed = await _attributeService.RemoveCategoryAttributeAsync(categoryId, attributeDefinitionId, cancellationToken);
        return removed ? NoContent() : NotFound();
    }

    // ================= Product Specifications =================

    /// <summary>دریافت جدول مشخصات فنی یک محصول.</summary>
    [HttpGet("products/{productId:int}/specs")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<ProductSpecValueDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ProductSpecValueDto>>> GetProductSpecs(
        int productId,
        CancellationToken cancellationToken)
        => Ok(await _attributeService.GetProductSpecsAsync(productId, cancellationToken));

    /// <summary>ثبت یا جایگزینی کامل جدول مشخصات فنی یک محصول.</summary>
    [HttpPut("products/{productId:int}/specs")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(IReadOnlyList<ProductSpecValueDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<IReadOnlyList<ProductSpecValueDto>>> SetProductSpecs(
        int productId,
        [FromBody] SetProductSpecsDto dto,
        CancellationToken cancellationToken)
        => Ok(await _attributeService.SetProductSpecsAsync(productId, dto, cancellationToken));

    // ================= Built-in Niche Presets =================

    /// <summary>
    /// اعمال پریست آمادهٔ صنفی (پوشاک: <c>clothing</c>، ابزارآلات: <c>tools</c>) به‌صورت idempotent:
    /// درخت دسته‌بندی، ویژگی‌ها، گزینه‌ها و نگاشت‌های ارث‌بری را خودکار می‌سازد.
    /// </summary>
    [HttpPost("admin/catalog/apply-preset/{presetName}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ApplyCatalogPresetResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApplyCatalogPresetResultDto>> ApplyPreset(
        string presetName,
        CancellationToken cancellationToken)
        => Ok(await _attributeService.ApplyCatalogPresetAsync(presetName, cancellationToken));
}