using Asp.Versioning;
using Application.Entities;
using BusinessLogic.DTOs.Return;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Batch 64 — درخواست مرجوعی بسته‌به‌بسته.
///
/// مشتری داخل ۷ روز پس از تحویل، برای یک بستهٔ تحویل‌شده درخواست می‌دهد؛ فروشندهٔ همان بسته یا ادمین
/// تصمیم می‌گیرد. تأیید، مرجوعی جزئی و ثبت مبلغ برگشت را انجام می‌دهد و برگشت واقعی پول فقط با
/// شمارهٔ پیگیری بانکی (ادمین) تأیید می‌شود.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
[Authorize]
public class ReturnRequestsController : ControllerBase
{
    private readonly IReturnRequestService _returnRequestService;

    public ReturnRequestsController(IReturnRequestService returnRequestService)
    {
        _returnRequestService = returnRequestService;
    }

    /// <summary>ثبت درخواست مرجوعی برای یک بستهٔ تحویل‌شده (حداکثر ۷ روز پس از تحویل).</summary>
    [HttpPost("orders/{orderId:int}/return-requests")]
    [ProducesResponseType(typeof(ReturnRequestDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ReturnRequestDto>> Create(
        int orderId,
        [FromBody] CreateReturnRequestDto dto,
        CancellationToken cancellationToken)
        => Ok(await _returnRequestService.CreateAsync(orderId, dto, cancellationToken));

    /// <summary>درخواست‌های مرجوعی یک سفارش؛ مشتری فقط سفارش خودش را می‌بیند و ادمین همه را.</summary>
    [HttpGet("orders/{orderId:int}/return-requests")]
    [ProducesResponseType(typeof(IReadOnlyList<ReturnRequestDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<ReturnRequestDto>>> GetForOrder(
        int orderId,
        CancellationToken cancellationToken)
        => Ok(await _returnRequestService.GetForOrderAsync(orderId, cancellationToken));

    /// <summary>صف درخواست‌های مرجوعی؛ فروشنده فقط بسته‌های خودش را می‌بیند و ادمین همه را.</summary>
    [HttpGet("return-requests")]
    [ProducesResponseType(typeof(PagedResult<ReturnRequestDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<ReturnRequestDto>>> GetQueue(
        [FromQuery] ReturnRequestStatus? status,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await _returnRequestService.GetQueueAsync(status, pageNumber, pageSize, cancellationToken));

    /// <summary>تصمیم فروشنده/ادمین؛ تأیید، مرجوعی جزئی و ثبت مبلغ برگشت را انجام می‌دهد.</summary>
    [HttpPost("return-requests/{returnRequestId:int}/decision")]
    [ProducesResponseType(typeof(ReturnRequestDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ReturnRequestDto>> Decide(
        int returnRequestId,
        [FromBody] DecideReturnRequestDto dto,
        CancellationToken cancellationToken)
        => Ok(await _returnRequestService.DecideAsync(returnRequestId, dto, cancellationToken));

    /// <summary>تأیید برگشت واقعی پول مرجوعی در بانک (فقط ادمین) با شمارهٔ پیگیری.</summary>
    [HttpPost("return-requests/{returnRequestId:int}/refund/confirm")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ReturnRequestDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ReturnRequestDto>> ConfirmRefund(
        int returnRequestId,
        [FromBody] ConfirmReturnRefundDto dto,
        CancellationToken cancellationToken)
        => Ok(await _returnRequestService.ConfirmRefundAsync(returnRequestId, dto, cancellationToken));
}