using Asp.Versioning;
using BusinessLogic.DTOs.Shipping;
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
[Route("api/v{version:apiVersion}/shipping-methods")]
public class ShippingMethodsController : ControllerBase
{
    private readonly IShippingMethodService _shippingMethodService;

    public ShippingMethodsController(IShippingMethodService shippingMethodService)
    {
        _shippingMethodService = shippingMethodService;
    }

    /// <summary>دریافت فهرست روش‌های ارسال فعال.</summary>
    [HttpGet]
    [AllowAnonymous]
    [OutputCache(PolicyName = OutputCachePolicies.ReferenceData)]
    [ProducesResponseType(typeof(IEnumerable<ShippingMethodDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IEnumerable<ShippingMethodDto>>> GetAll(CancellationToken cancellationToken)
        => Ok(await _shippingMethodService.GetAllAsync(cancellationToken));

    /// <summary>دریافت مشخصات یک روش ارسال بر اساس شناسه.</summary>
    [HttpGet("{id:int}")]
    [AllowAnonymous]
    [OutputCache(PolicyName = OutputCachePolicies.ReferenceData)]
    [ProducesResponseType(typeof(ShippingMethodDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ShippingMethodDto>> GetById(int id, CancellationToken cancellationToken)
    {
        var result = await _shippingMethodService.GetByIdAsync(id, cancellationToken);
        return result == null ? NotFound() : Ok(result);
    }

    /// <summary>ایجاد روش ارسال جدید توسط ادمین.</summary>
    [HttpPost]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ShippingMethodDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ShippingMethodDto>> Create([FromBody] CreateShippingMethodDto dto, CancellationToken cancellationToken)
    {
        var created = await _shippingMethodService.CreateAsync(dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.ReferenceData, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.ShippingMethodId }, created);
    }

    /// <summary>ویرایش روش ارسال توسط ادمین.</summary>
    [HttpPut("{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ShippingMethodDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ShippingMethodDto>> Update(int id, [FromBody] UpdateShippingMethodDto dto, CancellationToken cancellationToken)
    {
        var updated = await _shippingMethodService.UpdateAsync(id, dto, cancellationToken);
        if (updated == null)
            return NotFound();

        await this.EvictOutputCacheTagAsync(OutputCacheTags.ReferenceData, cancellationToken);
        return Ok(updated);
    }

    /// <summary>حذف روش ارسال توسط ادمین.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var deleted = await _shippingMethodService.DeleteAsync(id, cancellationToken);
        if (!deleted)
            return NotFound();

        await this.EvictOutputCacheTagAsync(OutputCacheTags.ReferenceData, cancellationToken);
        return NoContent();
    }

    /// <summary>Phase 17 (Batch 103): دریافت فهرست تعرفه‌های استانی یک روش ارسال.</summary>
    [HttpGet("{id:int}/zones")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<ShippingMethodZoneDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ShippingMethodZoneDto>>> GetZones(int id, CancellationToken cancellationToken)
        => Ok(await _shippingMethodService.GetZonesAsync(id, cancellationToken));

    /// <summary>Phase 17 (Batch 103): ثبت یا ویرایش تعرفهٔ استانی یک روش ارسال توسط ادمین.</summary>
    [HttpPut("{id:int}/zones/{provinceId:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ShippingMethodZoneDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ShippingMethodZoneDto>> UpsertZone(
        int id,
        int provinceId,
        [FromBody] UpsertShippingMethodZoneDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _shippingMethodService.UpsertZoneAsync(id, provinceId, dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.ReferenceData, cancellationToken);
        return Ok(result);
    }

    /// <summary>Phase 17 (Batch 103): حذف تعرفهٔ استانی یک روش ارسال توسط ادمین.</summary>
    [HttpDelete("{id:int}/zones/{provinceId:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteZone(int id, int provinceId, CancellationToken cancellationToken)
    {
        var deleted = await _shippingMethodService.DeleteZoneAsync(id, provinceId, cancellationToken);
        if (!deleted)
            return NotFound();

        await this.EvictOutputCacheTagAsync(OutputCacheTags.ReferenceData, cancellationToken);
        return NoContent();
    }
}