using Asp.Versioning;
using BusinessLogic.DTOs.Finance;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Batch 51 (FIN-07): گزارش‌های دفتر مالی. فقط ادمین؛ دفتر الحاقی است و اینجا فقط خوانده می‌شود.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/finance")]
[Authorize(Policy = "AdminOnly")]
public class FinanceController : ControllerBase
{
    private readonly ILedgerService _ledgerService;

    public FinanceController(ILedgerService ledgerService)
    {
        _ledgerService = ledgerService;
    }

    /// <summary>اسناد دفتر با فیلتر سفارش، فروشنده، حساب و بازهٔ زمانی (UTC).</summary>
    [HttpGet("ledger")]
    [ProducesResponseType(typeof(PagedResult<LedgerTransactionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<LedgerTransactionDto>>> GetLedger(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] int? orderId = null,
        [FromQuery] int? sellerId = null,
        [FromQuery] string? account = null,
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null,
        CancellationToken cancellationToken = default)
    {
        if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
            throw new Application.Exceptions.UnprocessableEntityException("بازهٔ زمانی نامعتبر است.", "INVALID_DATE_RANGE");

        var result = await _ledgerService.GetLedgerAsync(
            pageNumber, pageSize, orderId, sellerId, account, fromUtc, toUtc, cancellationToken);
        return Ok(result);
    }

    /// <summary>تراز آزمایشی؛ جمع بدهکار و بستانکار هر حساب (و جمع کل) را نشان می‌دهد.</summary>
    [HttpGet("trial-balance")]
    [ProducesResponseType(typeof(TrialBalanceDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<TrialBalanceDto>> GetTrialBalance(
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null,
        CancellationToken cancellationToken = default)
    {
        if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
            throw new Application.Exceptions.UnprocessableEntityException("بازهٔ زمانی نامعتبر است.", "INVALID_DATE_RANGE");

        return Ok(await _ledgerService.GetTrialBalanceAsync(fromUtc, toUtc, cancellationToken));
    }
}