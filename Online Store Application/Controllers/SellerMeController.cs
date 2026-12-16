using Application.Entities;
using Asp.Versioning;
using BusinessLogic.DTOs.Seller;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Online_Store_Application.Filters;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Batch 65 — نمای «خودِ فروشنده»: سفارش‌ها، بدهی‌ها و صورت‌حساب.
/// هویت از توکن می‌آید؛ هیچ شناسهٔ فروشنده‌ای از مسیر پذیرفته نمی‌شود.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/sellers/me")]
[Authorize]
[MarketplaceOnly]
public class SellerMeController : ControllerBase
{
    private readonly ISellerMeService _sellerMeService;

    public SellerMeController(ISellerMeService sellerMeService)
    {
        _sellerMeService = sellerMeService;
    }

    /// <summary>سفارش‌های فروشندهٔ جاری با صفحه‌بندی و فیلتر وضعیت/تاریخ/شمارهٔ سفارش.</summary>
    [HttpGet("orders")]
    [ProducesResponseType(typeof(PagedResult<SellerOrderDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<PagedResult<SellerOrderDto>>> GetOrders(
        [FromQuery] OrderStatus? status,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        [FromQuery] string? orderNumber,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await _sellerMeService.GetOrdersAsync(
            status, fromUtc, toUtc, orderNumber, pageNumber, pageSize, cancellationToken));

    /// <summary>بدهی‌های فروشندهٔ جاری (بازپس‌گیری مرجوعی/لغو) با فیلتر تسویه‌شده/باز.</summary>
    [HttpGet("debts")]
    [ProducesResponseType(typeof(PagedResult<SellerDebtDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<SellerDebtDto>>> GetDebts(
        [FromQuery] bool? settled,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await _sellerMeService.GetDebtsAsync(settled, pageNumber, pageSize, cancellationToken));

    /// <summary>
    /// صورت‌حساب فروشندهٔ جاری: فروش بسته‌های تحویل‌شده، کمیسیون، ارسال، تسویه‌های پرداخت‌شده/در انتظار
    /// و بدهی‌های ایجادشده/باز در بازه. بدون بازه، همهٔ تاریخ.
    /// </summary>
    [HttpGet("statement")]
    [ProducesResponseType(typeof(SellerStatementDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<SellerStatementDto>> GetStatement(
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        CancellationToken cancellationToken = default)
        => Ok(await _sellerMeService.GetStatementAsync(fromUtc, toUtc, cancellationToken));
}