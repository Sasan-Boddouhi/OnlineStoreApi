using Application.Common.Queries;
using Application.Entities;
using Asp.Versioning;
using BusinessLogic.DTOs.ProductSubcategory;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using BusinessLogic.Specifications.ProductSubcategories;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Phase 0: مدیریت زیردسته‌بندی محصول.
/// IProductSubcategoryService از قبل کامل بود اما هیچ Controllerی آن را در معرض HTTP قرار نمی‌داد.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/[controller]")]
public class SubcategoriesController : ControllerBase
{
    private readonly IProductSubcategoryService _subcategoryService;

    private static readonly QueryParseContext<ProductSubcategory> QueryContext = new()
    {
        AllowedFields = new HashSet<string>(ProductSubcategoryQueryConfig.AllowedFields),
        MaxPageSize = 100,
        CaseInsensitive = true
    };

    public SubcategoriesController(IProductSubcategoryService subcategoryService)
    {
        _subcategoryService = subcategoryService;
    }

    /// <summary>جستجو و دریافت فهرست زیردسته‌بندی‌ها با فیلتر و صفحه‌بندی.</summary>
    [HttpGet]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PagedResult<ProductSubcategoryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<ProductSubcategoryDto>>> Get(
        [FromQuery] string? filter,
        [FromQuery] string? sort,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var parseResult = StringQueryParser.TryParse<ProductSubcategory>(
            filter, sort, QueryContext, pageNumber, pageSize);

        if (!parseResult.Success)
        {
            return QueryProblem.Create(HttpContext, "Invalid query syntax", parseResult.Errors);
        }

        var normalized = QueryPolicy.Normalize(parseResult.Value!, QueryContext);
        var validation = QueryPolicy.Validate(normalized, QueryContext);

        if (!validation.Success)
        {
            return QueryProblem.Create(HttpContext, "Invalid query values", validation.Errors);
        }

        var result = await _subcategoryService.GetByQueryAsync(validation.Value!, cancellationToken);
        return Ok(result);
    }

    /// <summary>دریافت مشخصات یک زیردسته‌بندی بر اساس شناسه.</summary>
    [HttpGet("{id:int}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ProductSubcategoryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductSubcategoryDto>> GetById(int id, CancellationToken cancellationToken)
    {
        var result = await _subcategoryService.GetByIdAsync(id, cancellationToken);
        return result == null ? NotFound() : Ok(result);
    }

    /// <summary>دریافت تعداد زیردسته‌بندی‌های یک دسته‌بندی مشخص.</summary>
    [HttpGet("by-category/{categoryId:int}/count")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SubcategoryCountDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<SubcategoryCountDto>> GetCountByCategory(int categoryId, CancellationToken cancellationToken)
    {
        var count = await _subcategoryService.GetCountByCategoryIdAsync(categoryId, cancellationToken);
        return Ok(new SubcategoryCountDto { CategoryId = categoryId, Count = count });
    }

    /// <summary>ایجاد زیردسته‌بندی جدید.</summary>
    [HttpPost]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(ProductSubcategoryDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProductSubcategoryDto>> Create(
        [FromBody] CreateProductSubcategoryDto dto,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var created = await _subcategoryService.CreateAsync(dto, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.SubcategoryId }, created);
    }

    /// <summary>ویرایش مشخصات زیردسته‌بندی موجود.</summary>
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
        [FromBody] UpdateProductSubcategoryDto dto,
        CancellationToken cancellationToken)
    {
        if (id != dto.SubcategoryId)
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = "ID mismatch",
                Instance = HttpContext.Request.Path
            });

        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var updated = await _subcategoryService.UpdateAsync(dto, cancellationToken);
        if (updated == null)
            return NotFound();

        return NoContent();
    }

    /// <summary>حذف زیردسته‌بندی.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var deleted = await _subcategoryService.DeleteAsync(id, cancellationToken);
        if (!deleted)
            return NotFound();

        return NoContent();
    }
}