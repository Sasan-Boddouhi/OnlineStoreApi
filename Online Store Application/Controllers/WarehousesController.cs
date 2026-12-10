using System.Security.Claims;
using Application.Common.Constants;
using Application.Exceptions;
using BusinessLogic.DTOs.Warehouse;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Online_Store_Application.Controllers;

using Asp.Versioning;

[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/[controller]")]
[Authorize]
public class WarehousesController : ControllerBase
{
    private readonly IWarehouseService _warehouseService;
    private readonly ISellerService _sellerService;
    private readonly ICurrentUserService _currentUserService;

    public WarehousesController(
        IWarehouseService warehouseService,
        ISellerService sellerService,
        ICurrentUserService currentUserService)
    {
        _warehouseService = warehouseService;
        _sellerService = sellerService;
        _currentUserService = currentUserService;
    }

    private int GetCurrentUserId()
    {
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!string.IsNullOrEmpty(userIdClaim) && int.TryParse(userIdClaim, out var parsedId))
        {
            return parsedId;
        }

        return _currentUserService.GetCurrentUserId();
    }

    private Task<bool> IsAdminAsync(CancellationToken cancellationToken)
        => _currentUserService.HasPermissionAsync(PermissionCodes.SellerManage, cancellationToken);

    /// <summary>دریافت فهرست انبارها.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<WarehouseDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<PagedResult<WarehouseDto>>> GetAll(
        [FromQuery] int? sellerId,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        if (!await IsAdminAsync(cancellationToken))
        {
            var userId = GetCurrentUserId();
            var seller = await _sellerService.GetByUserIdAsync(userId, cancellationToken);
            if (seller == null)
            {
                return Ok(new PagedResult<WarehouseDto> { PageNumber = pageNumber, PageSize = pageSize });
            }

            sellerId = seller.SellerId;
        }

        var warehouses = await _warehouseService.GetAllAsync(sellerId, pageNumber, pageSize, cancellationToken);
        return Ok(warehouses);
    }

    /// <summary>دریافت مشخصات انبار بر اساس شناسه.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(WarehouseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WarehouseDto>> GetById(int id, CancellationToken cancellationToken = default)
    {
        var warehouse = await _warehouseService.GetByIdAsync(id, cancellationToken);
        if (warehouse == null) return NotFound();

        if (!await IsAdminAsync(cancellationToken))
        {
            var userId = GetCurrentUserId();
            var seller = await _sellerService.GetByUserIdAsync(userId, cancellationToken);
            if (seller == null || warehouse.SellerId != seller.SellerId)
                return Forbid();
        }

        return Ok(warehouse);
    }

    /// <summary>ایجاد انبار جدید.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(WarehouseDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<WarehouseDto>> Create([FromBody] CreateWarehouseDto dto, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);

        var userId = GetCurrentUserId();

        if (!await IsAdminAsync(cancellationToken))
        {
            var seller = await _sellerService.GetByUserIdAsync(userId, cancellationToken);
            if (seller == null)
            {
                throw new ForbiddenException("تنها فروشندگان و مدیران مجاز به ثبت انبار هستند.", "NOT_A_SELLER");
            }

            dto.SellerId = seller.SellerId;
        }

        var warehouse = await _warehouseService.CreateAsync(dto, userId, cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = warehouse.WarehouseId }, warehouse);
    }

    /// <summary>ویرایش مشخصات انبار.</summary>
    [HttpPut("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult> Update(int id, [FromBody] UpdateWarehouseDto dto, CancellationToken cancellationToken = default)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        if (id != dto.WarehouseId)
            return BadRequest(new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = "ID mismatch",
                Instance = HttpContext.Request.Path
            });

        var userId = GetCurrentUserId();
        var warehouse = await _warehouseService.UpdateAsync(userId, id, dto, cancellationToken);
        if (warehouse == null) return NotFound();
        return NoContent();
    }

    /// <summary>حذف انبار.</summary>
    [HttpDelete("{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult> Delete(int id, CancellationToken cancellationToken = default)
    {
        var userId = GetCurrentUserId();
        var deleted = await _warehouseService.DeleteAsync(id, userId, cancellationToken);
        if (!deleted) return NotFound();
        return NoContent();
    }
}