using Asp.Versioning;
using BusinessLogic.DTOs.Store;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Phase 16 (Batch 94) — تنظیمات پویای فروشگاه (برند، رنگ، اطلاعات تماس، نماد اعتماد، ارسال رایگان و حالت تک‌فروشنده/مارکت‌پلیس).
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
public class StoreSettingsController : ControllerBase
{
    private readonly IStoreSettingsService _storeSettingsService;

    public StoreSettingsController(IStoreSettingsService storeSettingsService)
    {
        _storeSettingsService = storeSettingsService;
    }

    /// <summary>دریافت تنظیمات عمومی و هویت بصری فروشگاه (بدون نیاز به احراز هویت؛ برای بوت فرانت‌اند).</summary>
    [HttpGet("store/settings")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PublicStoreSettingsDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PublicStoreSettingsDto>> GetPublicSettings(CancellationToken cancellationToken)
        => Ok(await _storeSettingsService.GetSettingsAsync(cancellationToken));

    /// <summary>ویرایش تنظیمات فروشگاه، برندینگ، آستانهٔ ارسال رایگان و حالت SingleVendor/Marketplace توسط ادمین.</summary>
    [HttpPut("admin/store/settings")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(PublicStoreSettingsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PublicStoreSettingsDto>> UpdateSettings(
        [FromBody] UpdateStoreSettingsDto dto,
        CancellationToken cancellationToken)
        => Ok(await _storeSettingsService.UpdateSettingsAsync(dto, cancellationToken));
}