using Application.Options;
using Asp.Versioning;
using BusinessLogic.DTOs.App;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Online_Store_Application.Controllers;

/// <summary>Batch 56: پیکربندی عمومی کلاینت (ناشناس). نسخهٔ کمینه و آدرس به‌روزرسانی اپ.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/app")]
public class AppController : ControllerBase
{
    private readonly ClientAppsOptions _options;

    public AppController(IOptions<ClientAppsOptions> options)
    {
        _options = options.Value;
    }

    /// <summary>نسخه‌های کمینه و آدرس‌های به‌روزرسانی؛ همین endpoint حتی برای اپ قدیمی باز است.</summary>
    [HttpGet("config")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AppConfigDto), StatusCodes.Status200OK)]
    public ActionResult<AppConfigDto> GetConfig() => Ok(new AppConfigDto
    {
        MinimumWebVersion = _options.MinimumWebVersion,
        MinimumAndroidVersion = _options.MinimumAndroidVersion,
        MinimumIosVersion = _options.MinimumIosVersion,
        AndroidUpdateUrl = _options.AndroidUpdateUrl,
        IosUpdateUrl = _options.IosUpdateUrl
    });
}