using BusinessLogic.DTOs.Listing;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;

namespace Online_Store_Application.Controllers;

using Asp.Versioning;

/// <summary>
/// Batch 58 (PM-09): فقط خواندن موجودی در دسترس می‌ماند. ثبت/افزایش موجودی از مسیر
/// <c>POST listings/{id}/inventory</c> انجام می‌شود؛ endpointهای <c>POST inventory</c> و
/// <c>inventory/add-stock</c> حذف شدند.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/inventory")]
[Authorize(Policy = "AdminOnly")]
// F-04: موجودی زنده است؛ پاسخ کهنه باعث افزودن کالای ناموجود به سبد می‌شد.
[OutputCache(NoStore = true)]
public class InventoryController : ControllerBase
{
    private readonly IInventoryService _inventoryService;

    public InventoryController(IInventoryService inventoryService)
    {
        _inventoryService = inventoryService;
    }

    /// <summary>دریافت موجودی در دسترس یک پیشنهاد فروش.</summary>
    [HttpGet("available/{listingId:int}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ListingAvailabilityDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ListingAvailabilityDto>> GetAvailable(int listingId, CancellationToken cancellationToken = default)
    {
        var available = await _inventoryService.GetAvailableAsync(listingId, cancellationToken);
        return Ok(new ListingAvailabilityDto { ListingId = listingId, AvailableQuantity = available });
    }
}