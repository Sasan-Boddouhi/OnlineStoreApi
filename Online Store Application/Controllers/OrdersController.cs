using Application.Entities;
using Application.Interfaces;
using Asp.Versioning;
using BusinessLogic.DTOs.Invoice;
using BusinessLogic.DTOs.Order;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Online_Store_Application.Extensions;

namespace Online_Store_Application.Controllers;

[Authorize]
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/orders")]
public class OrdersController : ControllerBase
{
    private readonly IOrderQueryService _orderQueryService;
    private readonly IOrderLifecycleService _orderLifecycleService;
    private readonly IInvoiceService _invoiceService;
    private readonly IOrderTimelineService _orderTimelineService;
    private readonly IOrderBankTransferService _bankTransferService;
    private readonly ICurrentUserService _currentUser;

    public OrdersController(
        IOrderQueryService orderQueryService,
        IOrderLifecycleService orderLifecycleService,
        IInvoiceService invoiceService,
        IOrderTimelineService orderTimelineService,
        IOrderBankTransferService bankTransferService,
        ICurrentUserService currentUser)
    {
        _orderQueryService = orderQueryService;
        _orderLifecycleService = orderLifecycleService;
        _invoiceService = invoiceService;
        _orderTimelineService = orderTimelineService;
        _bankTransferService = bankTransferService;
        _currentUser = currentUser;
    }

    /// <summary>دریافت فهرست سفارش‌های کاربر جاری.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<OrderDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<OrderDto>>> GetOrders(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.GetCurrentUserId();
        var orders = await _orderQueryService.GetOrdersAsync(userId, pageNumber, pageSize, cancellationToken);
        return Ok(orders);
    }

    /// <summary>دریافت فهرست تمام سفارش‌ها با قابلیت فیلتر وضعیت و صفحه‌بندی (مخصوص ادمین).</summary>
    [HttpGet("admin")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(PagedResult<OrderDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<OrderDto>>> GetAdminOrders(
        [FromQuery] OrderStatus? status,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        [FromQuery] string? phoneNumber,
        [FromQuery] string? orderNumber,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var result = await _orderQueryService.GetAdminOrdersAsync(
            status, pageNumber, pageSize, fromUtc, toUtc, phoneNumber, orderNumber, cancellationToken);
        return Ok(result);
    }

    /// <summary>دریافت جزئیات یک سفارش بر اساس شناسه.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(OrderDetailsDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderDetailsDto>> GetOrderById(
        int id,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetCurrentUserId();
        var order = await _orderQueryService.GetOrderDetailsAsync(
            userId,
            id,
            cancellationToken);

        if (order is null)
            return NotFound();

        return Ok(order);
    }

    /// <summary>
    /// Batch 74 (N11): دریافت رسید غیررسمی سفارش با شمارهٔ ترتیبی، تفکیک فروشندگان، تخفیف/ارسال و VAT صفر.
    /// </summary>
    [HttpGet("{id:int}/receipt")]
    [ProducesResponseType(typeof(OrderReceiptDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderReceiptDto>> GetReceipt(
        int id,
        CancellationToken cancellationToken = default)
    {
        var receipt = await _invoiceService.GetOrderReceiptAsync(id, cancellationToken);
        if (receipt is null)
            return NotFound();

        return Ok(receipt);
    }

    /// <summary>Phase 17 (Batch 105): دریافت خط زمانی تغییرات وضعیت سفارش برای مالک سفارش یا ادمین.</summary>
    [HttpGet("{id:int}/timeline")]
    [ProducesResponseType(typeof(IReadOnlyList<OrderStatusHistoryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<OrderStatusHistoryDto>>> GetTimeline(
        int id,
        CancellationToken cancellationToken = default)
        => Ok(await _orderTimelineService.GetTimelineAsync(id, cancellationToken));

    /// <summary>
    /// Phase 17 (Batch 112): ثبت ارسال سفارش توسط ادمین (قابل استفاده در هر دو حالت SingleVendor و Marketplace).
    /// </summary>
    [HttpPost("{id:int}/ship")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrderDto>> Ship(
        int id,
        [FromBody] ShipOrderRequest? request,
        CancellationToken cancellationToken)
        => Ok(await _orderLifecycleService.MarkShippedAsync(id, request ?? new ShipOrderRequest(), cancellationToken));

    /// <summary>
    /// Phase 3: تحویل سفارش و ایجاد تسویهٔ فروشندگان.
    /// عملیات مدیریتی است، پس Policy ادمین لازم دارد.
    /// </summary>
    [HttpPost("{id:int}/deliver")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderDto>> Deliver(int id, CancellationToken cancellationToken)
        => Ok(await _orderLifecycleService.MarkDeliveredAsync(id, cancellationToken));

    // Batch 7 (F-17): endpoint «POST {id}/confirm» حذف شد. تأیید سفارش فقط با پرداخت موفق انجام می‌شود
    // (verify/webhook/ثبت دستی پرداخت)؛ تأیید ادمین بی‌پرداخت هیچ‌گاه برای ادمین کار نمی‌کرد (فقط مالک سفارش).

    /// <summary>
    /// لغو سفارش. مشتری فقط سفارش خودش را لغو می‌کند؛ ادمین هر سفارشی را.
    /// سفارش ارسال‌شده، تحویل‌شده یا مرجوعی لغو نمی‌شود (409).
    /// </summary>
    [HttpPost("{id:int}/cancel")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrderDto>> Cancel(int id, CancellationToken cancellationToken)
        => Ok(await _orderLifecycleService.CancelOrderAsync(id, cancellationToken));

    /// <summary>مرجوع کردن سفارش توسط ادمین.</summary>
    [HttpPost("{id:int}/return")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderDto>> ReturnOrder(int id, CancellationToken cancellationToken)
        => Ok(await _orderLifecycleService.MarkReturnedAsync(id, cancellationToken));

    /// <summary>Phase 17 (Batch 108): ثبت شماره پیگیری و نشانی تصویر فیش کارت‌به‌کارت توسط مشتری مالک سفارش.</summary>
    [HttpPost("{id:int}/bank-transfer/receipt")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<OrderDto>> SubmitBankTransferReceipt(
        int id,
        [FromBody] SubmitBankTransferReceiptDto dto,
        CancellationToken cancellationToken)
        => Ok(await _bankTransferService.SubmitReceiptAsync(id, dto, cancellationToken));

    /// <summary>Phase 17 (Batch 110/112): آپلود مستقیم تصویر فیش کارت‌به‌کارت توسط مشتری مالک سفارش در فضای خصوصی.</summary>
    [HttpPost("{id:int}/bank-transfer/receipt/upload")]
    [EnableRateLimiting(RateLimitPolicies.PublicSubmission)]
    [RequestSizeLimit(10 * 1024 * 1024)]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<OrderDto>> UploadBankTransferReceipt(
        int id,
        IFormFile? file,
        [FromForm] string? reference,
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

        await using var stream = file.OpenReadStream();
        return Ok(await _bankTransferService.UploadReceiptAsync(
            id,
            reference,
            stream,
            file.FileName,
            file.ContentType ?? "application/octet-stream",
            file.Length,
            cancellationToken));
    }

    /// <summary>Phase 17 (Batch 112): دریافت امن تصویر فیش واریزی سفارش (فقط مالک سفارش یا ادمین/مالی).</summary>
    [HttpGet("{id:int}/bank-transfer/receipt/file")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> GetBankTransferReceiptFile(int id, CancellationToken cancellationToken)
    {
        var (stream, contentType, _) = await _bankTransferService.GetReceiptFileAsync(id, cancellationToken);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Cache-Control"] = "private, no-store";
        return File(stream, contentType);
    }

    /// <summary>Phase 17 (Batch 108): تأیید دریافت واریز کارت‌به‌کارت سفارش توسط ادمین.</summary>
    [HttpPost("{id:int}/bank-transfer/confirm")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrderDto>> ConfirmBankTransfer(
        int id,
        [FromBody] ConfirmBankTransferDto dto,
        CancellationToken cancellationToken)
        => Ok(await _bankTransferService.ConfirmAsync(id, dto, cancellationToken));
}