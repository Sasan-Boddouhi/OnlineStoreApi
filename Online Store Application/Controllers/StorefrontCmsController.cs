using Application.Entities;
using Asp.Versioning;
using BusinessLogic.DTOs.Contact;
using BusinessLogic.DTOs.Operations;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.DTOs.Storefront;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Online_Store_Application.Extensions;

namespace Online_Store_Application.Controllers;

/// <summary>
/// Phase 16 (Batch 98) — مدیریت محتوای سبک ویترین فروشگاه (بنرها، صفحات ثابت و منوهای ناوبری).
/// </summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
public class StorefrontCmsController : ControllerBase
{
    private readonly IStorefrontCmsService _cms;
    private readonly IAdminOperationsService _ops;
    private readonly IContactMessageService _contact;

    public StorefrontCmsController(
        IStorefrontCmsService cms,
        IAdminOperationsService ops,
        IContactMessageService contact)
    {
        _cms = cms;
        _ops = ops;
        _contact = contact;
    }

    // ================= Public Storefront Reads =================

    /// <summary>دریافت بنرهای فعال در بازهٔ زمانی جاری (قابل فیلتر بر اساس جایگاه نمایش).</summary>
    [HttpGet("storefront/banners")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<StoreBannerDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<StoreBannerDto>>> GetPublicBanners(
        [FromQuery] BannerPlacement? placement,
        CancellationToken cancellationToken)
        => Ok(await _cms.GetPublicBannersAsync(placement, cancellationToken));

    /// <summary>دریافت فهرست صفحات ثابت منتشرشده.</summary>
    [HttpGet("storefront/pages")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<StaticPageDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<StaticPageDto>>> GetPublishedPages(CancellationToken cancellationToken)
        => Ok(await _cms.GetPublishedPagesAsync(cancellationToken));

    /// <summary>دریافت یک صفحهٔ ثابت منتشرشده بر اساس اسلاگ (مثلاً about، terms، return-policy).</summary>
    [HttpGet("storefront/pages/{slug}")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(StaticPageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StaticPageDto>> GetPublishedPageBySlug(string slug, CancellationToken cancellationToken)
    {
        var page = await _cms.GetPublishedPageBySlugAsync(slug, cancellationToken);
        return page is null ? NotFound() : Ok(page);
    }

    /// <summary>دریافت درخت منوهای ناوبری (هدر، فوتر، موبایل).</summary>
    [HttpGet("storefront/menus")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(IReadOnlyList<NavigationMenuItemDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<NavigationMenuItemDto>>> GetPublicMenus(
        [FromQuery] MenuLocation? location,
        CancellationToken cancellationToken)
        => Ok(await _cms.GetPublicMenusAsync(location, cancellationToken));

    /// <summary>Phase 17 (Batch 104): خوراک پویا برای تولید sitemap.xml سئو (محصولات، دسته‌ها، کالکشن‌ها، برندها و صفحات ثابت).</summary>
    [HttpGet("storefront/sitemap")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SitemapFeedDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<SitemapFeedDto>> GetSitemapFeed(CancellationToken cancellationToken)
        => Ok(await _ops.GetSitemapFeedAsync(cancellationToken));

    // ================= Admin CMS CRUD =================

    /// <summary>فهرست تمام بنرها (شامل زمان‌بندی‌شده و غیرفعال) برای پنل ادمین.</summary>
    [HttpGet("admin/storefront/banners")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(IReadOnlyList<StoreBannerDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<StoreBannerDto>>> GetAllBanners(CancellationToken cancellationToken)
        => Ok(await _cms.GetAllBannersAsync(cancellationToken));

    [HttpPost("admin/storefront/banners")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(StoreBannerDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<StoreBannerDto>> CreateBanner(
        [FromBody] UpsertStoreBannerDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _cms.CreateBannerAsync(dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPut("admin/storefront/banners/{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(StoreBannerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<StoreBannerDto>> UpdateBanner(
        int id,
        [FromBody] UpsertStoreBannerDto dto,
        CancellationToken cancellationToken)
    {
        var updated = await _cms.UpdateBannerAsync(id, dto, cancellationToken);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpDelete("admin/storefront/banners/{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeleteBanner(int id, CancellationToken cancellationToken)
        => await _cms.DeleteBannerAsync(id, cancellationToken) ? NoContent() : NotFound();

    [HttpGet("admin/storefront/pages")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(IReadOnlyList<StaticPageDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<StaticPageDto>>> GetAllPages(CancellationToken cancellationToken)
        => Ok(await _cms.GetAllPagesAsync(cancellationToken));

    [HttpPost("admin/storefront/pages")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(StaticPageDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<StaticPageDto>> CreatePage(
        [FromBody] UpsertStaticPageDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _cms.CreatePageAsync(dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPut("admin/storefront/pages/{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(StaticPageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<StaticPageDto>> UpdatePage(
        int id,
        [FromBody] UpsertStaticPageDto dto,
        CancellationToken cancellationToken)
    {
        var updated = await _cms.UpdatePageAsync(id, dto, cancellationToken);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpDelete("admin/storefront/pages/{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> DeletePage(int id, CancellationToken cancellationToken)
        => await _cms.DeletePageAsync(id, cancellationToken) ? NoContent() : NotFound();

    [HttpPost("admin/storefront/menus")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(NavigationMenuItemDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<NavigationMenuItemDto>> CreateMenuItem(
        [FromBody] UpsertNavigationMenuItemDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _cms.CreateMenuItemAsync(dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPut("admin/storefront/menus/{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(NavigationMenuItemDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<NavigationMenuItemDto>> UpdateMenuItem(
        int id,
        [FromBody] UpsertNavigationMenuItemDto dto,
        CancellationToken cancellationToken)
    {
        var updated = await _cms.UpdateMenuItemAsync(id, dto, cancellationToken);
        return updated is null ? NotFound() : Ok(updated);
    }

    [HttpDelete("admin/storefront/menus/{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult> DeleteMenuItem(int id, CancellationToken cancellationToken)
        => await _cms.DeleteMenuItemAsync(id, cancellationToken) ? NoContent() : NotFound();

    // ================= Contact Us Form (Phase 17 Batch 108) =================

    /// <summary>ثبت پیام جدید از فرم «تماس با ما»ی ویترین (عمومی).</summary>
    [HttpPost("storefront/contact")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.PublicSubmission)]
    [ProducesResponseType(typeof(ContactMessageDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ContactMessageDto>> SubmitContactMessage(
        [FromBody] CreateContactMessageDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _contact.SubmitAsync(dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    /// <summary>مشاهدهٔ پیام‌های فرم تماس با ما در پنل ادمین.</summary>
    [HttpGet("admin/contact-messages")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(PagedResult<ContactMessageDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResult<ContactMessageDto>>> GetContactMessages(
        [FromQuery] ContactMessageStatus? status,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await _contact.GetAllAsync(status, pageNumber, pageSize, cancellationToken));

    /// <summary>به‌روزرسانی وضعیت و یادداشت داخلی یک پیام تماس با ما.</summary>
    [HttpPatch("admin/contact-messages/{id:int}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ContactMessageDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ContactMessageDto>> UpdateContactMessage(
        int id,
        [FromBody] UpdateContactMessageDto dto,
        CancellationToken cancellationToken)
    {
        var updated = await _contact.UpdateStatusAsync(id, dto, cancellationToken);
        return updated is null ? NotFound() : Ok(updated);
    }
}