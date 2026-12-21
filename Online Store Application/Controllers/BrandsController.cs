using Asp.Versioning;
using BusinessLogic.DTOs.Brand;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Online_Store_Application.Extensions;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Online_Store_Application.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/brands")]
public class BrandsController : ControllerBase
{
    private readonly IBrandService _brandService;

    public BrandsController(IBrandService brandService)
    {
        _brandService = brandService;
    }

    /// <summary>دریافت فهرست برندهای فعال.</summary>
    [HttpGet]
    [AllowAnonymous]
    [OutputCache(PolicyName = OutputCachePolicies.ReferenceData)]
    [ProducesResponseType(typeof(IEnumerable<BrandDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<BrandDto>>> GetAll(CancellationToken cancellationToken)
        => Ok(await _brandService.GetAllAsync(cancellationToken));

    /// <summary>دریافت مشخصات یک برند بر اساس شناسه.</summary>
    [HttpGet("{id:int}")]
    [AllowAnonymous]
    [OutputCache(PolicyName = OutputCachePolicies.ReferenceData)]
    [ProducesResponseType(typeof(BrandDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BrandDto>> GetById(int id, CancellationToken cancellationToken)
    {
        var result = await _brandService.GetByIdAsync(id, cancellationToken);
        return result == null ? NotFound() : Ok(result);
    }

    /// <summary>Phase 17 (Batch 115): دریافت مشخصات یک برند فعال بر اساس شناسهٔ سئو (Slug).</summary>
    [HttpGet("by-slug/{slug}")]
    [AllowAnonymous]
    [OutputCache(PolicyName = OutputCachePolicies.ReferenceData)]
    [ProducesResponseType(typeof(BrandDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BrandDto>> GetBySlug(string slug, CancellationToken cancellationToken)
    {
        var result = await _brandService.GetBySlugAsync(slug, cancellationToken);
        return result == null ? NotFound() : Ok(result);
    }

    /// <summary>ایجاد برند جدید توسط ادمین.</summary>
    [HttpPost]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(BrandDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<BrandDto>> Create([FromBody] CreateBrandDto dto, CancellationToken cancellationToken)
    {
        var created = await _brandService.CreateAsync(dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.ReferenceData, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.BrandId }, created);
    }

    /// <summary>ویرایش برند توسط ادمین.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(BrandDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<BrandDto>> Update(int id, [FromBody] UpdateBrandDto dto, CancellationToken cancellationToken)
    {
        var updated = await _brandService.UpdateAsync(id, dto, cancellationToken);
        if (updated == null)
            return NotFound();

        await this.EvictOutputCacheTagAsync(OutputCacheTags.ReferenceData, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return Ok(updated);
    }

    /// <summary>حذف (غیرفعال‌سازی) برند توسط ادمین.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var deleted = await _brandService.DeleteAsync(id, cancellationToken);
        if (!deleted)
            return NotFound();

        await this.EvictOutputCacheTagAsync(OutputCacheTags.ReferenceData, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return NoContent();
    }
}