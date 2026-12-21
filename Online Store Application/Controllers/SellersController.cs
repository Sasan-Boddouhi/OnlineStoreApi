using Application.Common.Constants;
using Application.Exceptions;
using Application.Interfaces;
using Asp.Versioning;
using BusinessLogic.DTOs.Seller;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Online_Store_Application.Extensions;
using Online_Store_Application.Filters;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Phase 2 — مدیریت فروشندگان. مجوزدهی با Policyهای موجود انجام می‌شود (RBAC فاز ۱)،
/// نه با بررسی دستی نقش.
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/[controller]")]
public class SellersController : ControllerBase
{
    private readonly ISellerService _sellerService;
    private readonly ICurrentUserService _currentUserService;

    public SellersController(ISellerService sellerService, ICurrentUserService currentUserService)
    {
        _sellerService = sellerService;
        _currentUserService = currentUserService;
    }

    /// <summary>ایجاد فروشگاه و ثبت درخواست فروشندگی.</summary>
    [HttpPost]
    [Authorize]
    [MarketplaceOnly]
    [ProducesResponseType(typeof(SellerDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<SellerDto>> Create(
        [FromBody] CreateSellerDto dto,
        CancellationToken cancellationToken)
    {
        if (!await _currentUserService.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken))
        {
            var userId = _currentUserService.GetCurrentUserId();
            dto.UserId = userId;
        }

        var created = await _sellerService.CreateAsync(dto, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.SellerId }, created);
    }

    /// <summary>دریافت فهرست تمام فروشندگان (مخصوص ادمین).</summary>
    [HttpGet]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(PagedResult<SellerDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<SellerDto>>> GetAll(
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await _sellerService.GetAllAsync(pageNumber, pageSize, cancellationToken));

    /// <summary>
    /// Phase 8 (R36): پروفایل فروشگاهِ کاربر لاگین‌شده.
    ///
    /// چرا لازم است: بدون این endpoint فروشنده باید sellerId خودش را از جای دیگری
    /// می‌دانست؛ و هر جای دیگری که اشتباه پر شود، یعنی دیدن داشبورد فروشندهٔ دیگر.
    /// 404 برای کاربری که فروشگاه ندارد عمدی است — نه 403، تا وجود/عدم وجود فروشگاه لو نرود.
    /// </summary>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(SellerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SellerDto>> GetMe(CancellationToken cancellationToken)
    {
        var userId = _currentUserService.GetCurrentUserId();

        var seller = await _sellerService.GetByUserIdAsync(userId, cancellationToken);

        if (seller is null)
            throw new NotFoundException("برای این کاربر فروشگاهی ثبت نشده است.", "SELLER_NOT_FOUND");

        return Ok(seller);
    }

    /// <summary>پروفایل عمومی فروشگاه برای صفحهٔ فروشنده. Batch 50: بدون شناسهٔ کاربر/KYC/بانک و فقط فروشندهٔ تأییدشده.</summary>
    [HttpGet("{id:int}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SellerPublicDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SellerPublicDto>> GetById(int id, CancellationToken cancellationToken)
        => Ok(await _sellerService.GetPublicByIdAsync(id, cancellationToken));

    /// <summary>Phase 17 (Batch 116): پروفایل عمومی فروشگاه بر اساس شناسهٔ سئو (Slug)؛ فقط فروشندهٔ تأییدشده و فعال.</summary>
    [HttpGet("by-slug/{slug}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SellerPublicDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SellerPublicDto>> GetBySlug(string slug, CancellationToken cancellationToken)
        => Ok(await _sellerService.GetPublicBySlugAsync(slug, cancellationToken));

    /// <summary>Batch 50 (CEO-03): ارسال مدارک KYC و حساب بانکی توسط فروشندهٔ جاری.</summary>
    [HttpPut("me/kyc")]
    [Authorize]
    [MarketplaceOnly]
    [ProducesResponseType(typeof(SellerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<SellerDto>> SubmitKyc(
        [FromBody] SubmitSellerKycDto dto,
        CancellationToken cancellationToken)
    {
        var userId = _currentUserService.GetCurrentUserId();
        return Ok(await _sellerService.SubmitKycAsync(userId, dto, cancellationToken));
    }

    /// <summary>Batch 50: تأیید KYC و وارسی حساب بانکی توسط ادمین.</summary>
    [HttpPost("{id:int}/approve")]
    [Authorize(Policy = "AdminOnly")]
    [MarketplaceOnly]
    [ProducesResponseType(typeof(SellerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SellerDto>> ApproveKyc(
        int id,
        [FromBody] SellerKycDecisionDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _sellerService.ApproveKycAsync(id, dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return Ok(result);
    }

    /// <summary>Batch 50: رد KYC با دلیل الزامی توسط ادمین.</summary>
    [HttpPost("{id:int}/reject")]
    [Authorize(Policy = "AdminOnly")]
    [MarketplaceOnly]
    [ProducesResponseType(typeof(SellerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<SellerDto>> RejectKyc(
        int id,
        [FromBody] SellerKycDecisionDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _sellerService.RejectKycAsync(id, dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return Ok(result);
    }

    /// <summary>Batch 50: تعلیق KYC با دلیل الزامی توسط ادمین؛ پیشنهادهای فعال غیرفعال می‌شوند.</summary>
    [HttpPost("{id:int}/suspend")]
    [Authorize(Policy = "AdminOnly")]
    [MarketplaceOnly]
    [ProducesResponseType(typeof(SellerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<SellerDto>> SuspendKyc(
        int id,
        [FromBody] SellerKycDecisionDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _sellerService.SuspendKycAsync(id, dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return Ok(result);
    }

    /// <summary>ویرایش مشخصات عمومی فروشگاه توسط فروشنده مالک.</summary>
    [HttpPut("{id:int}")]
    [Authorize]
    [ProducesResponseType(typeof(SellerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<SellerDto>> Update(
        int id,
        [FromBody] UpdateSellerProfileDto dto,
        CancellationToken cancellationToken)
    {
        if (!await _currentUserService.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken))
        {
            var userId = _currentUserService.GetCurrentUserId();
            var seller = await _sellerService.GetByIdAsync(id, cancellationToken);
            if (seller == null) return NotFound();
            if (seller.UserId != userId)
                return Forbid();
        }

        var updated = await _sellerService.UpdateProfileAsync(id, dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return Ok(updated);
    }

    /// <summary>ویرایش کامل مشخصات و وضعیت فروشگاه توسط ادمین.</summary>
    [HttpPut("{id:int}/admin")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(SellerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<SellerDto>> UpdateByAdmin(
        int id,
        [FromBody] UpdateSellerDto dto,
        CancellationToken cancellationToken)
    {
        var updated = await _sellerService.UpdateAsync(id, dto, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return Ok(updated);
    }

    /// <summary>حذف فروشگاه توسط ادمین.</summary>
    [HttpDelete("{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        await _sellerService.DeleteAsync(id, cancellationToken);
        await this.EvictOutputCacheTagAsync(OutputCacheTags.Products, cancellationToken);
        return NoContent();
    }
}