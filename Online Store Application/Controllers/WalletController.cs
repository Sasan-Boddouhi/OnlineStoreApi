using Application.Interfaces;
using Asp.Versioning;
using BusinessLogic.DTOs.Wallet;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Threading;
using System.Threading.Tasks;

namespace Online_Store_Application.Controllers;

/// <summary>Phase 17 (Batch 105) — کیف پول / اعتبار خرید مشتری و مدیریت شارژ/کسر توسط ادمین.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
public class WalletController : ControllerBase
{
    private readonly IWalletService _walletService;
    private readonly ICurrentUserService _currentUser;

    public WalletController(IWalletService walletService, ICurrentUserService currentUser)
    {
        _walletService = walletService;
        _currentUser = currentUser;
    }

    /// <summary>مشاهدهٔ موجودی و تاریخچهٔ تراکنش‌های کیف پول کاربر جاری.</summary>
    [HttpGet("wallet/me")]
    [Authorize]
    [ProducesResponseType(typeof(WalletSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<WalletSummaryDto>> GetMyWallet(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.GetCurrentUserId();
        return Ok(await _walletService.GetSummaryAsync(userId, pageNumber, pageSize, cancellationToken));
    }

    /// <summary>مشاهدهٔ کیف پول و تراکنش‌های یک کاربر مشخص توسط ادمین.</summary>
    [HttpGet("admin/wallets/{userId:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(WalletSummaryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WalletSummaryDto>> GetUserWallet(
        int userId,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await _walletService.GetSummaryAsync(userId, pageNumber, pageSize, cancellationToken));

    /// <summary>شارژ، کش‌بک یا کسر دستی اعتبار کیف پول یک کاربر توسط ادمین (با پشتیبانی از DeduplicationKey).</summary>
    [HttpPost("admin/wallets/{userId:int}/adjust")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(WalletTransactionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<WalletTransactionDto>> AdjustUserWallet(
        int userId,
        [FromBody] AdjustWalletRequest request,
        CancellationToken cancellationToken)
        => Ok(await _walletService.AdjustByAdminAsync(userId, request, cancellationToken));
}