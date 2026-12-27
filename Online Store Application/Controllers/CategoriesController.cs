using Asp.Versioning;
using BusinessLogic.DTOs.ProductCategory;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Online_Store_Application.Extensions;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Phase 0: مدیریت دسته‌بندی محصول.
/// پیش از این، ProductCategoryService هیچ مسیر HTTP نداشت و دسته‌بندی‌ها فقط با SQL/Seed قابل ساخت بودند.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/[controller]")]
public class CategoriesController : ControllerBase
{
    private readonly IProductCategoryService _categoryService;

    public CategoriesController(IProductCategoryService categoryService)
    {
        _categoryService = categoryService;
    }

    /// <summary>دریافت فهرست تمام دسته‌بندی‌های فعال.</summary>
    [HttpGet]
    [AllowAnonymous]
    [OutputCache(PolicyName = OutputCachePolicies.ReferenceData)]
    [ProducesResponseType(typeof(IEnumerable<ProductCategoryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<ProductCategoryDto>>> GetAll(CancellationToken cancellationToken)
    {
        var result = await _categoryService.GetAllAsync(cancellationToken);
        return Ok(result);
    }

    /// <summary>دریافت ساختار درختی چندسطحی دسته‌بندی‌ها به همراه فرزندان و زیردسته‌ها.</summary>
    [HttpGet("tree")]
    [AllowAnonymous]
    [OutputCache(PolicyName = OutputCachePolicies.ReferenceData)]
    [ProducesResponseType(typeof(IEnumerable<CategoryTreeDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<CategoryTreeDto>>> GetTree(CancellationToken cancellationToken)
    {
        var result = await _categoryService.GetTreeAsync(cancellationToken);
        return Ok(result);
    }

    /// <summary>Phase 16 (Batch 95): دریافت دسته‌بندی فعال بر اساس شناسهٔ یکتای سئو همراه با مسیر ناوبری (Breadcrumbs).</summary>
    [HttpGet("by-slug/{slug}")]
    [AllowAnonymous]
    [OutputCache(PolicyName = OutputCachePolicies.ReferenceData)]
    [ProducesResponseType(typeof(ProductCategoryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductCategoryDto>> GetBySlug(string slug, CancellationToken cancellationToken)
    {
        var result = await _categoryService.GetBySlugAsync(slug, cancellationToken);
        return result == null ? NotFound() : Ok(result);
    }

    /// <summary>دریافت مشخصات یک دسته‌بندی بر اساس شناسه.</summary>
    [HttpGet("{id:int}")]
    [AllowAnonymous]
    [OutputCache(PolicyName = OutputCachePolicies.ReferenceData)]
    [ProducesResponseType(typeof(ProductCategoryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductCategoryDto>> GetById(int id, CancellationToken cancellationToken)
    {
        var result = await _categoryService.GetByIdAsync(id, cancellationToken);
        return result == null ? NotFound() : Ok(result);
    }

    /// <summary>ایجاد دسته‌بندی جدید.</summary>
    [HttpPost]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(ProductCategoryDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProductCategoryDto>> Create(
        [FromBody] CreateProductCategoryDto dto,
        CancellationToken cancellationToken)
    {

        var created = await _categoryService.CreateAsync(dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.ReferenceData, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.ProductCategoryId }, created);
    }

    /// <summary>ویرایش مشخصات دسته‌بندی موجود.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult> Update(
        int id,
        [FromBody] UpdateProductCategoryDto dto,
        CancellationToken cancellationToken)
    {
        if (id != dto.ProductCategoryId)
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = "ID mismatch",
                Instance = HttpContext.Request.Path
            });


        var updated = await _categoryService.UpdateAsync(dto, cancellationToken);
        if (updated == null)
            return NotFound();

        await this.EvictOutputCacheTagAsync(OutputCacheTags.ReferenceData, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return NoContent();
    }

    /// <summary>حذف دسته‌بندی.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var deleted = await _categoryService.DeleteAsync(id, cancellationToken);
        if (!deleted)
            return NotFound();

        await this.EvictOutputCacheTagAsync(OutputCacheTags.ReferenceData, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return NoContent();
    }
}