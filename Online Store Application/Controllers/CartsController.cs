using Application.Exceptions;
using Application.Interfaces;
using Asp.Versioning;
using BusinessLogic.DTOs.Cart;
using BusinessLogic.DTOs.Order;
using BusinessLogic.Services.Interfaces;
using BusinessLogic.Validators.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.AspNetCore.RateLimiting;
using Online_Store_Application.Extensions;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Phase 4 — سبد خرید.
///
/// سبد مهمان با هدر <c>X-Cart-Session</c> شناسایی می‌شود و سبد کاربر با توکن.
/// اگر هر دو حاضر باشند، توکن مقدم است و سبد مهمان فقط از طریق
/// <c>POST /carts/merge</c> ادغام می‌شود — تا کاربر ناخواسته سبد قبلی‌اش را از دست ندهد.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/carts")]
// F-04: سبد به هدر X-Cart-Session یا توکن وابسته است و هرگز کش نمی‌شود.
[OutputCache(NoStore = true)]
public class CartsController : ControllerBase
{
    /// <summary>هدر شناسهٔ نشست برای سبد مهمان.</summary>
    public const string SessionHeader = "X-Cart-Session";

    /// <summary>Batch 63: کلید idempotency درخواست checkout (هدر بر بدنه مقدم است).</summary>
    public const string IdempotencyHeader = "Idempotency-Key";

    private readonly ICartService _cartService;
    private readonly ICheckoutService _checkoutService;
    private readonly ICurrentUserService _currentUser;

    public CartsController(ICartService cartService, ICheckoutService checkoutService, ICurrentUserService currentUser)
    {
        _cartService = cartService;
        _checkoutService = checkoutService;
        _currentUser = currentUser;
    }

    private int? UserId => _currentUser.TryGetCurrentUserId();

    private string? SessionId
    {
        get
        {
            var value = Request.Headers[SessionHeader].FirstOrDefault();

            if (string.IsNullOrWhiteSpace(value))
                return null;

            // Batch 48 (PM-12): the guest session id must be a GUID; arbitrary strings are guessable.
            if (!CartSessionId.IsValid(value))
                throw new UnprocessableEntityException(
                    "شناسهٔ نشست سبد باید یک GUID معتبر باشد.", "CART_SESSION_INVALID");

            return value;
        }
    }

    /// <summary>سبد فعلی؛ برای مهمان ساخته می‌شود.</summary>
    [HttpGet("current")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(CartDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<CartDto>> GetCurrent(CancellationToken cancellationToken)
        => Ok(await _cartService.GetCartAsync(UserId, SessionId, cancellationToken));

    /// <summary>افزودن قلم به سبد.</summary>
    [HttpPost("items")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.CartMutation)]
    [ProducesResponseType(typeof(CartDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<CartDto>> AddItem(
        [FromBody] AddCartItemDto dto,
        CancellationToken cancellationToken)
        => Ok(await _cartService.AddItemAsync(UserId, SessionId, dto, cancellationToken));

    /// <summary>تغییر تعداد یک قلم.</summary>
    [HttpPut("items/{listingId:int}")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.CartMutation)]
    [ProducesResponseType(typeof(CartDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<CartDto>> UpdateQuantity(
        int listingId,
        [FromBody] UpdateCartItemDto dto,
        CancellationToken cancellationToken)
        => Ok(await _cartService.UpdateQuantityAsync(UserId, SessionId, listingId, dto.Quantity, cancellationToken));

    /// <summary>حذف یک قلم.</summary>
    [HttpDelete("items/{listingId:int}")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.CartMutation)]
    [ProducesResponseType(typeof(CartDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CartDto>> RemoveItem(int listingId, CancellationToken cancellationToken)
        => Ok(await _cartService.RemoveItemAsync(UserId, SessionId, listingId, cancellationToken));

    /// <summary>خالی‌کردن سبد.</summary>
    [HttpDelete("current")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.CartMutation)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<ActionResult> Clear(CancellationToken cancellationToken)
    {
        await _cartService.ClearCartAsync(UserId, SessionId, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// ادغام سبد مهمان در سبد کاربر پس از ورود.
    /// شناسهٔ نشست از هدر خوانده می‌شود، نه از بدنه — تا کاربر نتواند
    /// سبد مهمانِ دیگری را به حساب خودش منتقل کند.
    /// </summary>
    [HttpPost("merge")]
    [Authorize]
    [ProducesResponseType(typeof(CartDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<CartDto>> Merge(CancellationToken cancellationToken)
    {
        var userId = UserId ?? throw new UnauthorizedException("کاربر شناسایی نشد.", "UNAUTHENTICATED");
        var sessionId = SessionId;

        if (sessionId is null)
            return Ok(await _cartService.GetCartAsync(userId, null, cancellationToken));

        return Ok(await _cartService.MergeAnonymousCartAsync(sessionId, userId, cancellationToken));
    }

    /// <summary>
    /// Batch 63 — پیش‌فاکتور سبد: همان مبالغ checkout (جمع اقلام، تخفیف، ارسال و مبلغ قابل پرداخت)
    /// بدون ساخت سفارش، رزرو موجودی یا مصرف کوپن. برای مهمان و کاربر کار می‌کند.
    /// </summary>
    [HttpPost("quote")]
    [AllowAnonymous]
    [EnableRateLimiting("CheckoutLimiter")]
    [ProducesResponseType(typeof(CartQuoteDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<CartQuoteDto>> Quote(
        [FromBody] CartQuoteRequest dto,
        CancellationToken cancellationToken)
        => Ok(await _checkoutService.QuoteAsync(UserId, SessionId, dto, cancellationToken));

    /// <summary>
    /// تبدیل سبد به سفارش.
    /// Batch 63: کلید idempotency از هدر <c>Idempotency-Key</c> یا بدنه خوانده می‌شود؛ درخواست تکراری
    /// با همان کلید همان سفارش را برمی‌گرداند و سفارش دوم ساخته نمی‌شود.
    /// </summary>
    [HttpPost("checkout")]
    [Authorize]
    [EnableRateLimiting("CheckoutLimiter")]
    [ProducesResponseType(typeof(OrderDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<OrderDto>> Checkout(
        [FromBody] CheckoutDto dto,
        CancellationToken cancellationToken)
    {
        var headerKey = Request.Headers[IdempotencyHeader].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(headerKey))
            dto.IdempotencyKey = headerKey;

        return Ok(await _checkoutService.CheckoutAsync(UserId, SessionId, dto, cancellationToken));
    }
}