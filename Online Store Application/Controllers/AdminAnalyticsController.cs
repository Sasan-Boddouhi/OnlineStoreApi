using Asp.Versioning;
using BusinessLogic.DTOs.Analytics;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Phase 17 (Batch 100) — داشبورد تحلیلی و عملیاتی فروشگاه برای مدیران.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/admin/analytics")]
[Authorize(Policy = "AdminOnly")]
public class AdminAnalyticsController : ControllerBase
{
    private readonly IAdminAnalyticsService _analytics;

    public AdminAnalyticsController(IAdminAnalyticsService analytics)
    {
        _analytics = analytics;
    }

    /// <summary>نمای کلی شاخص‌های فروش، سفارش‌ها، مشتریان جدید، کالاهای کم‌موجودی و کارهای در انتظار اقدام.</summary>
    [HttpGet("overview")]
    [ProducesResponseType(typeof(AdminAnalyticsOverviewDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<AdminAnalyticsOverviewDto>> GetOverview(
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null,
        CancellationToken cancellationToken = default)
        => Ok(await _analytics.GetOverviewAsync(fromUtc, toUtc, cancellationToken));

    /// <summary>سری زمانی فروش روزانه برای رسم نمودار (حداکثر ۳۶۶ روز).</summary>
    [HttpGet("sales-series")]
    [ProducesResponseType(typeof(IReadOnlyList<DailySalesPointDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<IReadOnlyList<DailySalesPointDto>>> GetSalesSeries(
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null,
        CancellationToken cancellationToken = default)
        => Ok(await _analytics.GetSalesSeriesAsync(fromUtc, toUtc, cancellationToken));

    /// <summary>پرفروش‌ترین محصولات فروشگاه در بازهٔ انتخابی بر اساس درآمد و تعداد فروش.</summary>
    [HttpGet("top-products")]
    [ProducesResponseType(typeof(IReadOnlyList<AdminTopProductDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<IReadOnlyList<AdminTopProductDto>>> GetTopProducts(
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null,
        [FromQuery] int top = 10,
        CancellationToken cancellationToken = default)
        => Ok(await _analytics.GetTopProductsAsync(fromUtc, toUtc, top, cancellationToken));

    /// <summary>گزارش کالاهای کم‌موجودی یا ناموجود (با آستانهٔ دلخواه یا <c>MinimumStock</c> هر ردیف موجودی).</summary>
    [HttpGet("low-stock")]
    [ProducesResponseType(typeof(PagedResult<LowStockItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResult<LowStockItemDto>>> GetLowStock(
        [FromQuery] decimal? threshold = null,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await _analytics.GetLowStockAsync(threshold, pageNumber, pageSize, cancellationToken));
}