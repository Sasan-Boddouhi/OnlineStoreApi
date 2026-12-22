using Application.Entities;
using Asp.Versioning;
using BusinessLogic.DTOs.ProxyOrder;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Online_Store_Application.Extensions;
using Online_Store_Application.Filters;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Phase 18 (Batch 118) — سفارش خرید از خارج با لینک محصول (مدل خرید از ترکیه).
/// ماژول کاملاً اختیاری است و فقط وقتی <c>StoreSettings.EnableProxyOrders = true</c> باشد باز می‌شود.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
public sealed class ProxyOrdersController : ControllerBase
{
    private readonly IProxyOrderService _proxyOrders;

    public ProxyOrdersController(IProxyOrderService proxyOrders)
    {
        _proxyOrders = proxyOrders;
    }

    /// <summary>دریافت تنظیمات عمومی ماژول خرید با لینک (درصد کارمزد، وزن‌های پیشنهادی، فروشگاه‌های محبوب و راهنمای کارت‌به‌کارت).</summary>
    [HttpGet("proxy-orders/config")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ProxyOrderPublicConfigDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProxyOrderPublicConfigDto>> GetConfig(CancellationToken cancellationToken)
        => Ok(await _proxyOrders.GetPublicConfigAsync(cancellationToken));

    /// <summary>بررسی ایمن لینک محصول و تلاش برای استخراج عنوان، تصویر، قیمت و واحد پول.</summary>
    [HttpPost("proxy-orders/inspect-url")]
    [AllowAnonymous]
    [ProxyOrdersOnly]
    [EnableRateLimiting(RateLimitPolicies.PublicSubmission)]
    [ProducesResponseType(typeof(InspectProxyUrlResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<InspectProxyUrlResultDto>> InspectUrl(
        [FromBody] InspectProxyUrlRequest request,
        CancellationToken cancellationToken)
        => Ok(await _proxyOrders.InspectUrlAsync(request.Url, cancellationToken));

    /// <summary>محاسبهٔ لحظه‌ای پیش‌فاکتور ریالی سفارش خرید خارجی بدون ثبت در دیتابیس.</summary>
    [HttpPost("proxy-orders/quote")]
    [AllowAnonymous]
    [ProxyOrdersOnly]
    [ProducesResponseType(typeof(ProxyQuoteDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProxyQuoteDto>> Quote(
        [FromBody] ProxyQuoteRequest request,
        CancellationToken cancellationToken)
        => Ok(await _proxyOrders.QuoteAsync(request, cancellationToken));

    /// <summary>ثبت سفارش خرید با لینک و قفل نرخ ارز در سمت سرور (دریافت فوری شماره کارت جهت واریز).</summary>
    [HttpPost("proxy-orders")]
    [Authorize]
    [ProxyOrdersOnly]
    [ProducesResponseType(typeof(ProxyOrderDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProxyOrderDto>> Create(
        [FromBody] CreateProxyOrderDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _proxyOrders.CreateAsync(dto, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.ProxyOrderId }, created);
    }

    /// <summary>فهرست سفارش‌های خرید خارجی کاربر جاری.</summary>
    [HttpGet("proxy-orders/my")]
    [Authorize]
    [ProducesResponseType(typeof(PagedResult<ProxyOrderDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ProxyOrderDto>>> GetMyOrders(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await _proxyOrders.GetMyOrdersAsync(pageNumber, pageSize, cancellationToken));

    /// <summary>دریافت جزئیات یک سفارش خرید خارجی (فقط مالک یا ادمین).</summary>
    [HttpGet("proxy-orders/{id:int}")]
    [Authorize]
    [ProducesResponseType(typeof(ProxyOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProxyOrderDto>> GetById(int id, CancellationToken cancellationToken)
        => Ok(await _proxyOrders.GetByIdAsync(id, cancellationToken));

    /// <summary>ثبت شماره پیگیری فیش واریز کارت‌به‌کارت توسط مشتری.</summary>
    [HttpPost("proxy-orders/{id:int}/receipt")]
    [Authorize]
    [ProducesResponseType(typeof(ProxyOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProxyOrderDto>> SubmitReceipt(
        int id,
        [FromBody] SubmitProxyReceiptDto dto,
        CancellationToken cancellationToken)
        => Ok(await _proxyOrders.SubmitReceiptAsync(id, dto, cancellationToken));

    /// <summary>آپلود مستقیم تصویر فیش واریز در فضای خصوصی (خارج از wwwroot).</summary>
    [HttpPost("proxy-orders/{id:int}/receipt/upload")]
    [Authorize]
    [EnableRateLimiting(RateLimitPolicies.PublicSubmission)]
    [ProducesResponseType(typeof(ProxyOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProxyOrderDto>> UploadReceipt(
        int id,
        [FromForm] string? reference,
        IFormFile file,
        CancellationToken cancellationToken)
    {
        if (file is null)
            return BadRequest(new ProblemDetails { Status = 400, Title = "File required", Detail = "فایل تصویر فیش الزامی است." });

        await using var stream = file.OpenReadStream();
        return Ok(await _proxyOrders.UploadReceiptAsync(id, reference, stream, file.FileName, file.ContentType, file.Length, cancellationToken));
    }

    /// <summary>دانلود/نمایش ایمن تصویر فیش واریزی (فقط مالک یا ادمین).</summary>
    [HttpGet("proxy-orders/{id:int}/receipt/file")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetReceiptFile(int id, CancellationToken cancellationToken)
    {
        var (stream, contentType, fileName) = await _proxyOrders.GetReceiptFileAsync(id, cancellationToken);
        return File(stream, contentType, fileName);
    }

    /// <summary>لغو سفارش خرید خارجی (مشتری فقط تا قبل از تأیید پرداخت؛ ادمین تا قبل از تحویل).</summary>
    [HttpPost("proxy-orders/{id:int}/cancel")]
    [Authorize]
    [ProducesResponseType(typeof(ProxyOrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProxyOrderDto>> Cancel(
        int id,
        [FromQuery] string? reason = null,
        CancellationToken cancellationToken = default)
        => Ok(await _proxyOrders.CancelAsync(id, reason, cancellationToken));

    // ==================== مدیریت ادمین ====================

    [HttpGet("admin/proxy-orders")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(PagedResult<ProxyOrderDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ProxyOrderDto>>> GetAdminOrders(
        [FromQuery] ProxyOrderStatus? status = null,
        [FromQuery] string? search = null,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await _proxyOrders.GetAdminOrdersAsync(status, search, pageNumber, pageSize, cancellationToken));

    [HttpPost("admin/proxy-orders/{id:int}/confirm-payment")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ProxyOrderDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProxyOrderDto>> ConfirmPayment(
        int id,
        [FromBody] ConfirmProxyPaymentDto dto,
        CancellationToken cancellationToken)
        => Ok(await _proxyOrders.ConfirmPaymentAsync(id, dto, cancellationToken));

    [HttpPost("admin/proxy-orders/{id:int}/reject-receipt")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ProxyOrderDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProxyOrderDto>> RejectReceipt(
        int id,
        [FromBody] RejectProxyReceiptDto dto,
        CancellationToken cancellationToken)
        => Ok(await _proxyOrders.RejectReceiptAsync(id, dto, cancellationToken));

    [HttpPost("admin/proxy-orders/{id:int}/adjust-quote")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ProxyOrderDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProxyOrderDto>> AdjustQuote(
        int id,
        [FromBody] AdjustProxyQuoteDto dto,
        CancellationToken cancellationToken)
        => Ok(await _proxyOrders.AdjustQuoteAsync(id, dto, cancellationToken));

    [HttpPost("admin/proxy-orders/{id:int}/status")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ProxyOrderDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProxyOrderDto>> UpdateStatus(
        int id,
        [FromBody] UpdateProxyOrderStatusDto dto,
        CancellationToken cancellationToken)
        => Ok(await _proxyOrders.UpdateStatusAsync(id, dto, cancellationToken));

    [HttpPost("admin/proxy-orders/{id:int}/refund")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ProxyOrderDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProxyOrderDto>> Refund(
        int id,
        [FromBody] RefundProxyOrderDto dto,
        CancellationToken cancellationToken)
        => Ok(await _proxyOrders.RefundAsync(id, dto, cancellationToken));

    [HttpGet("admin/proxy-orders/settings")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ProxyOrderSettingsDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProxyOrderSettingsDto>> GetAdminSettings(CancellationToken cancellationToken)
        => Ok(await _proxyOrders.GetAdminSettingsAsync(cancellationToken));

    [HttpPut("admin/proxy-orders/settings")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ProxyOrderSettingsDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ProxyOrderSettingsDto>> UpdateAdminSettings(
        [FromBody] ProxyOrderSettingsDto dto,
        CancellationToken cancellationToken)
        => Ok(await _proxyOrders.UpdateAdminSettingsAsync(dto, cancellationToken));
}