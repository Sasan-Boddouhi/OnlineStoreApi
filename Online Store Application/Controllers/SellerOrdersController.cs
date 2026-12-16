using Asp.Versioning;
using BusinessLogic.DTOs.Dashboard;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Online_Store_Application.Filters;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Batch 58 (PM-09): مسیرهای سفارش فروشنده از داشبورد جدا شدند؛ یک کنترلر و یک سبک مسیر.
/// مالکیت/مجوز در <see cref="ISellerDashboardService"/> بررسی می‌شود.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/sellers/orders")]
[Authorize]
[MarketplaceOnly]
public class SellerOrdersController : ControllerBase
{
    private readonly ISellerDashboardService _dashboardService;

    public SellerOrdersController(ISellerDashboardService dashboardService)
    {
        _dashboardService = dashboardService;
    }

    /// <summary>دریافت اطلاعات کامل ارسال و اقلام سفارش فروشنده برای بسته‌بندی.</summary>
    [HttpGet("{orderId:int}")]
    [ProducesResponseType(typeof(SellerOrderDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SellerOrderDetailsDto>> GetSellerOrderDetails(
        int orderId,
        CancellationToken cancellationToken)
        => Ok(await _dashboardService.GetSellerOrderDetailsAsync(orderId, cancellationToken));

    /// <summary>ثبت ارسال بسته سفارش توسط فروشنده و تعیین کد رهگیری مرسوله.</summary>
    [HttpPost("{orderId:int}/groups/{groupId:int}/ship")]
    [ProducesResponseType(typeof(SellerOrderDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SellerOrderDetailsDto>> ShipSellerGroup(
        int orderId,
        int groupId,
        [FromBody] ShipSellerGroupRequest request,
        CancellationToken cancellationToken)
        => Ok(await _dashboardService.ShipSellerGroupAsync(orderId, groupId, request, cancellationToken));

    /// <summary>ثبت تحویل بسته سفارش توسط فروشنده یا ادمین و ایجاد فوری تسویه مالی برای این بسته.</summary>
    [HttpPost("{orderId:int}/groups/{groupId:int}/deliver")]
    [ProducesResponseType(typeof(SellerOrderDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SellerOrderDetailsDto>> DeliverSellerGroup(
        int orderId,
        int groupId,
        CancellationToken cancellationToken)
        => Ok(await _dashboardService.DeliverSellerGroupAsync(orderId, groupId, cancellationToken));
}