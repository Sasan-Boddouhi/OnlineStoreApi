using Application.Options;
using Asp.Versioning;
using BusinessLogic.DTOs.App;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Online_Store_Application.Controllers;

/// <summary>Batch 56 / Phase 16 (Batch 94): پیکربندی عمومی کلاینت (ناشناس). حالت فروشگاه، نسخهٔ کمینه و آدرس به‌روزرسانی اپ.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/app")]
public class AppController : ControllerBase
{
    private readonly ClientAppsOptions _options;
    private readonly IStoreSettingsService _storeSettingsService;

    public AppController(IOptions<ClientAppsOptions> options, IStoreSettingsService storeSettingsService)
    {
        _options = options.Value;
        _storeSettingsService = storeSettingsService;
    }

    /// <summary>حالت فروشگاه، نسخه‌های کمینه و آدرس‌های به‌روزرسانی؛ همین endpoint حتی برای اپ قدیمی باز است.</summary>
    [HttpGet("config")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AppConfigDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AppConfigDto>> GetConfig(CancellationToken cancellationToken) => Ok(new AppConfigDto
    {
        StoreMode = await _storeSettingsService.GetStoreModeAsync(cancellationToken),
        MinimumWebVersion = _options.MinimumWebVersion,
        MinimumAndroidVersion = _options.MinimumAndroidVersion,
        MinimumIosVersion = _options.MinimumIosVersion,
        AndroidUpdateUrl = _options.AndroidUpdateUrl,
        IosUpdateUrl = _options.IosUpdateUrl
    });
}