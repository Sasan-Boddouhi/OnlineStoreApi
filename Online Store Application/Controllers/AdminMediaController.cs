using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Options;
using Asp.Versioning;
using BusinessLogic.DTOs.Media;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Online_Store_Application.Controllers;

/// <summary>Phase 17 (Batch 108/113) — آپلود و حذف امن مدیای عمومی ادمین با کنترل ارجاع در دیتابیس و ثبت Audit.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/admin/media")]
[Authorize(Policy = "AdminOnly")]
public class AdminMediaController : ControllerBase
{
    private readonly IStorageService _storage;
    private readonly StorageSettings _settings;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAuditService _auditService;

    public AdminMediaController(
        IStorageService storage,
        IOptions<StorageSettings> settings,
        IUnitOfWork unitOfWork,
        IAuditService auditService)
    {
        _storage = storage;
        _settings = settings.Value;
        _unitOfWork = unitOfWork;
        _auditService = auditService;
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

    /// <summary>حذف امن یک فایل مدیای آپلودشده با URL (در صورت ارجاع در هر جدول دیتابیس، 409 برمی‌گرداند).</summary>
    [HttpDelete]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult> Delete([FromQuery] string url, CancellationToken cancellationToken)
    {
        var trimmed = url?.Trim();
        var publicPrefix = _settings.PublicBaseUrl.TrimEnd('/') + "/";
        if (string.IsNullOrWhiteSpace(trimmed)
            || !trimmed.StartsWith(publicPrefix, StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("..", StringComparison.Ordinal))
        {
            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = "نشانی فایل مدیا معتبر نیست.",
                Instance = HttpContext.Request.Path
            };
            problem.Extensions["code"] = "INVALID_MEDIA_URL";
            return BadRequest(problem);
        }

        var inUse =
            await _unitOfWork.Repository<ProductImage>().AnyAsync(i => i.Url == trimmed, cancellationToken)
            || await _unitOfWork.Repository<OrderItem>().AnyAsync(i => i.ProductImageUrl == trimmed, cancellationToken)
            || await _unitOfWork.Repository<Order>().AnyAsync(o => o.BankTransferReceiptUrl == trimmed, cancellationToken)
            || await _unitOfWork.Repository<StoreBanner>().AnyAsync(b => b.ImageUrl == trimmed || b.MobileImageUrl == trimmed, cancellationToken)
            || await _unitOfWork.Repository<StoreSettings>().AnyAsync(s => s.LogoUrl == trimmed || s.FaviconUrl == trimmed, cancellationToken)
            || await _unitOfWork.Repository<ProductCategory>().AnyAsync(c => c.ImageUrl == trimmed || c.IconUrl == trimmed, cancellationToken)
            || await _unitOfWork.Repository<Brand>().AnyAsync(b => b.LogoUrl == trimmed, cancellationToken)
            || await _unitOfWork.Repository<ProductCollection>().AnyAsync(c => c.BannerImageUrl == trimmed, cancellationToken);

        if (inUse)
            throw new ConflictException(
                "این فایل در بخش دیگری از فروشگاه استفاده شده و قابل حذف نیست.",
                ErrorCodes.ResourceInUse.Code);

        await _storage.DeleteAsync(trimmed, cancellationToken);
        await _auditService.RecordAsync(
            "Media.Deleted",
            "Media",
            Path.GetFileName(trimmed),
            $"url={trimmed}",
            cancellationToken);

        return NoContent();
    }
}