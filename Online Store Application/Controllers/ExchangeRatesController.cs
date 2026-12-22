using Asp.Versioning;
using BusinessLogic.DTOs.ExchangeRate;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Online_Store_Application.Controllers;

/// <summary>Phase 18 (Batch 118) — نرخ ارز زنده و مدیریت اسپرد/override دستی برای خرید از خارج.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
public sealed class ExchangeRatesController : ControllerBase
{
    private readonly IExchangeRateService _exchangeRates;

    public ExchangeRatesController(IExchangeRateService exchangeRates)
    {
        _exchangeRates = exchangeRates;
    }

    /// <summary>دریافت نرخ‌های مؤثر ارز (لیر ترکیه، دلار، یورو به ریال) برای نمایش عمومی و ماشین‌حساب خرید لینکی.</summary>
    [HttpGet("exchange-rates")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<PublicExchangeRateDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<PublicExchangeRateDto>>> GetPublic(CancellationToken cancellationToken)
        => Ok(await _exchangeRates.GetPublicRatesAsync(cancellationToken));

    /// <summary>فهرست کامل نرخ‌های ارز شامل نرخ خام بازار، اسپرد، بازهٔ ایمنی و وضعیت همگام‌سازی.</summary>
    [HttpGet("admin/exchange-rates")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(IReadOnlyList<ExchangeRateDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ExchangeRateDto>>> GetAllAdmin(CancellationToken cancellationToken)
        => Ok(await _exchangeRates.GetAllAdminAsync(cancellationToken));

    /// <summary>ویرایش نرخ دستی، اسپرد، گام گردکردن و بازهٔ ایمنی یک ارز.</summary>
    [HttpPut("admin/exchange-rates/{currencyCode}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ExchangeRateDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ExchangeRateDto>> Update(
        string currencyCode,
        [FromBody] UpdateExchangeRateDto dto,
        CancellationToken cancellationToken)
        => Ok(await _exchangeRates.UpdateAsync(currencyCode, dto, cancellationToken));

    /// <summary>دریافت فوری نرخ‌های تازه از منبع پیکربندی‌شده.</summary>
    [HttpPost("admin/exchange-rates/refresh")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ExchangeRateRefreshResultDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ExchangeRateRefreshResultDto>> Refresh(CancellationToken cancellationToken)
        => Ok(await _exchangeRates.RefreshFromProviderAsync(cancellationToken));

    /// <summary>تاریخچهٔ تغییرات نرخ یک ارز.</summary>
    [HttpGet("admin/exchange-rates/{currencyCode}/history")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(IReadOnlyList<ExchangeRateHistoryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ExchangeRateHistoryDto>>> GetHistory(
        string currencyCode,
        [FromQuery] int limit = 100,
        CancellationToken cancellationToken = default)
        => Ok(await _exchangeRates.GetHistoryAsync(currencyCode, limit, cancellationToken));
}