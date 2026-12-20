using Application.Interfaces;
using Asp.Versioning;
using BusinessLogic.DTOs.Engagement;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Online_Store_Application.Extensions;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Phase 16 (Batch 98) — لیست علاقه‌مندی‌ها (Wishlist) و اطلاع‌رسانی موجودشدن کالا («موجود شد خبرم کن»).
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
public class WishlistController : ControllerBase
{
    private readonly IEngagementService _engagement;
    private readonly ICurrentUserService _currentUser;

    public WishlistController(IEngagementService engagement, ICurrentUserService currentUser)
    {
        _engagement = engagement;
        _currentUser = currentUser;
    }

    /// <summary>دریافت لیست علاقه‌مندی‌های کاربر جاری.</summary>
    [HttpGet("wishlist")]
    [Authorize]
    [ProducesResponseType(typeof(IReadOnlyList<WishlistItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<WishlistItemDto>>> GetMyWishlist(CancellationToken cancellationToken)
        => Ok(await _engagement.GetMyWishlistAsync(_currentUser.GetCurrentUserId(), cancellationToken));

    /// <summary>افزودن محصول به لیست علاقه‌مندی‌ها (idempotent).</summary>
    [HttpPost("wishlist/{productId:int}")]
    [Authorize]
    [ProducesResponseType(typeof(WishlistItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WishlistItemDto>> AddToWishlist(int productId, CancellationToken cancellationToken)
        => Ok(await _engagement.AddToWishlistAsync(_currentUser.GetCurrentUserId(), productId, cancellationToken));

    /// <summary>حذف محصول از لیست علاقه‌مندی‌ها.</summary>
    [HttpDelete("wishlist/{productId:int}")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> RemoveFromWishlist(int productId, CancellationToken cancellationToken)
        => await _engagement.RemoveFromWishlistAsync(_currentUser.GetCurrentUserId(), productId, cancellationToken)
            ? NoContent()
            : NotFound();

    /// <summary>دریافت اشتراک‌های اطلاع‌رسانی موجودی کاربر جاری.</summary>
    [HttpGet("stock-alerts/my")]
    [Authorize]
    [ProducesResponseType(typeof(IReadOnlyList<StockAlertSubscriptionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IReadOnlyList<StockAlertSubscriptionDto>>> GetMyStockAlerts(CancellationToken cancellationToken)
        => Ok(await _engagement.GetMyStockAlertsAsync(_currentUser.GetCurrentUserId(), cancellationToken));

    /// <summary>ثبت درخواست «موجود شد خبرم کن» برای یک واریانت (مهمان با شماره موبایل یا کاربر لاگین‌شده).</summary>
    [HttpPost("products/variants/{variantId:int}/stock-alert")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.PublicSubmission)]
    [ProducesResponseType(typeof(StockAlertSubscriptionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<StockAlertSubscriptionDto>> SubscribeStockAlert(
        int variantId,
        [FromBody] CreateStockAlertDto? dto,
        CancellationToken cancellationToken)
        => Ok(await _engagement.SubscribeStockAlertAsync(_currentUser.TryGetCurrentUserId(), variantId, dto, cancellationToken));

    /// <summary>لغو اشتراک اطلاع‌رسانی موجودی کاربر جاری برای یک واریانت.</summary>
    [HttpDelete("products/variants/{variantId:int}/stock-alert")]
    [Authorize]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> UnsubscribeStockAlert(int variantId, CancellationToken cancellationToken)
        => await _engagement.UnsubscribeStockAlertAsync(_currentUser.GetCurrentUserId(), variantId, cancellationToken)
            ? NoContent()
            : NotFound();
}