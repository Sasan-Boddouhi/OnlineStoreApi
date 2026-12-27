using Application.Entities;
using Asp.Versioning;
using BusinessLogic.DTOs.Operations;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Online_Store_Application.Extensions;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Phase 17 (Batch 104) — عملیات گروهی کاتالوگ، خروجی CSV برای اکسل/حسابداری، و مانیتور صف اعلان‌ها (Outbox).
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/admin")]
public class AdminOperationsController : ControllerBase
{
    private readonly IAdminOperationsService _ops;

    public AdminOperationsController(IAdminOperationsService ops)
    {
        _ops = ops;
    }

    /// <summary>تغییر گروهی قیمت پیشنهادهای فروش بر اساس دسته، برند، فروشنده یا فهرست شناسه‌ها (با پیش‌نمایش DryRun).</summary>
    [HttpPost("catalog/bulk-price")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(BulkPriceUpdateResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<BulkPriceUpdateResult>> BulkUpdatePrices(
        [FromBody] BulkPriceUpdateRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _ops.BulkUpdatePricesAsync(request, cancellationToken);
        if (!result.DryRun && result.UpdatedCount > 0)
            await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return Ok(result);
    }

    /// <summary>افزایش یا کسر گروهی موجودی پیشنهادهای فروش.</summary>
    [HttpPost("catalog/bulk-stock")]
    [Authorize(Policy = "CanManageCatalog")]
    [ProducesResponseType(typeof(BulkStockUpdateResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<BulkStockUpdateResult>> BulkUpdateStock(
        [FromBody] BulkStockUpdateRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _ops.BulkUpdateStockAsync(request, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return Ok(result);
    }

    /// <summary>خروجی CSV سفارش‌ها با کدگذاری UTF-8 BOM (سازگار با اکسل فارسی).</summary>
    [HttpGet("exports/orders")]
    [Authorize(Policy = "AdminOnly")]
    [Produces("text/csv")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult> ExportOrdersCsv(
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        [FromQuery] OrderStatus? status,
        CancellationToken cancellationToken)
    {
        var bytes = await _ops.ExportOrdersCsvAsync(fromUtc, toUtc, status, cancellationToken);
        return File(bytes, "text/csv; charset=utf-8", "orders-export.csv");
    }

    /// <summary>خروجی CSV محصولات و موجودی/قیمت پایه با کدگذاری UTF-8 BOM.</summary>
    [HttpGet("exports/products")]
    [Authorize(Policy = "AdminOnly")]
    [Produces("text/csv")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult> ExportProductsCsv(
        [FromQuery] int? categoryId,
        [FromQuery] bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        var bytes = await _ops.ExportProductsCsvAsync(categoryId, includeInactive, cancellationToken);
        return File(bytes, "text/csv; charset=utf-8", "products-export.csv");
    }

    /// <summary>مشاهدهٔ صف پیام‌های خروجی (Outbox) با پوشاندن شمارهٔ موبایل گیرندگان.</summary>
    [HttpGet("outbox")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(PagedResult<OutboxMessageAdminDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<OutboxMessageAdminDto>>> GetOutboxMessages(
        [FromQuery] OutboxMessageStatus? status,
        [FromQuery] string? eventType,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await _ops.GetOutboxMessagesAsync(status, eventType, pageNumber, pageSize, cancellationToken));

    /// <summary>ارسال مجدد دستی یک پیام Outbox در وضعیت Failed.</summary>
    [HttpPost("outbox/{id:long}/retry")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(OutboxMessageAdminDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OutboxMessageAdminDto>> RetryOutboxMessage(
        long id,
        CancellationToken cancellationToken)
        => Ok(await _ops.RetryOutboxMessageAsync(id, cancellationToken));
}