using Application.Interfaces;
using Application.Options;
using Asp.Versioning;
using BusinessLogic.DTOs.Media;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.Threading;
using System.Threading.Tasks;

namespace Online_Store_Application.Controllers;

/// <summary>Phase 17 (Batch 108) — آپلود و حذف مدیای عمومی ادمین (لوگو، بنر، دسته‌بندی، برند، کالکشن، فیش).</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/admin/media")]
[Authorize(Policy = "AdminOnly")]
public class AdminMediaController : ControllerBase
{
    private readonly IStorageService _storage;
    private readonly StorageSettings _settings;

    public AdminMediaController(IStorageService storage, IOptions<StorageSettings> settings)
    {
        _storage = storage;
        _settings = settings.Value;
    }

    /// <summary>آپلود فایل تصویری عمومی (بررسی فرمت واقعی و سقف حجم).</summary>
    [HttpPost("upload")]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [ProducesResponseType(typeof(UploadedMediaDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<UploadedMediaDto>> Upload(
        IFormFile? file,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = "فایلی ارسال نشده است.",
                Instance = HttpContext.Request.Path
            };
            problem.Extensions["code"] = "FILE_REQUIRED";
            return BadRequest(problem);
        }

        if (file.Length > _settings.MaxFileSizeBytes)
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = $"حجم فایل حداکثر {_settings.MaxFileSizeBytes / 1024 / 1024} مگابایت است.",
                Instance = HttpContext.Request.Path
            };
            problem.Extensions["code"] = "FILE_TOO_LARGE";
            return BadRequest(problem);
        }

        await using var stream = file.OpenReadStream();
        var url = await _storage.SaveAsync(
            stream,
            file.FileName,
            file.ContentType ?? "application/octet-stream",
            cancellationToken);

        return StatusCode(StatusCodes.Status201Created, new UploadedMediaDto
        {
            Url = url,
            FileName = file.FileName,
            SizeBytes = file.Length
        });
    }

    /// <summary>حذف یک فایل مدیای آپلودشده با URL.</summary>
    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult> Delete([FromQuery] string url, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(url))
            return BadRequest();

        await _storage.DeleteAsync(url.Trim(), cancellationToken);
        return NoContent();
    }
}