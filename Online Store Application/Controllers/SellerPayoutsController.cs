using Asp.Versioning;
using BusinessLogic.DTOs.Payout;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Online_Store_Application.Filters;

namespace Online_Store_Application.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/seller-payouts")]
[Authorize]
[MarketplaceOnly]
public class SellerPayoutsController : ControllerBase
{
    private readonly ISellerPayoutService _payoutService;

    public SellerPayoutsController(ISellerPayoutService payoutService)
    {
        _payoutService = payoutService;
    }

    /// <summary>دریافت تسویه‌حساب‌های فروشنده جاری.</summary>
    [HttpGet("my")]
    [ProducesResponseType(typeof(PagedResult<SellerPayoutDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<SellerPayoutDto>>> GetMy(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var payouts = await _payoutService.GetMyPayoutsAsync(pageNumber, pageSize, cancellationToken);
        return Ok(payouts);
    }

    /// <summary>دریافت تمام تسویه‌حساب‌ها (مخصوص ادمین).</summary>
    [HttpGet]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(PagedResult<SellerPayoutDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<SellerPayoutDto>>> GetAll(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var payouts = await _payoutService.GetAllPayoutsAsync(pageNumber, pageSize, cancellationToken);
        return Ok(payouts);
    }

    /// <summary>
    /// ثبت پرداخت و تسویه حساب توسط ادمین. Batch 44: پیش از availableAtUtc → 409 PAYOUT_ON_HOLD؛ بدهی‌های باز فروشنده
    /// کسر و netAmount ثبت می‌شود؛ expectedNetAmount (اختیاری) اگر با خالص واقعی نخواند → 409 PAYOUT_NET_CHANGED.
    /// </summary>
    [HttpPost("{id:int}/pay")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(SellerPayoutDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SellerPayoutDto>> Pay(
        int id,
        [FromBody] MarkPayoutPaidRequest? request,
        CancellationToken cancellationToken = default)
    {
        var payout = await _payoutService.MarkAsPaidAsync(id, request?.Reference, request?.ExpectedNetAmount, cancellationToken);
        return Ok(payout);
    }

    /// <summary>لغو تسویه‌حساب توسط ادمین.</summary>
    [HttpPost("{id:int}/cancel")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(SellerPayoutDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SellerPayoutDto>> Cancel(
        int id,
        CancellationToken cancellationToken = default)
    {
        var payout = await _payoutService.CancelPayoutAsync(id, cancellationToken);
        return Ok(payout);
    }
}