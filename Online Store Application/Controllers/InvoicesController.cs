using System.ComponentModel.DataAnnotations;
using Asp.Versioning;
using BusinessLogic.DTOs.Invoice;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Online_Store_Application.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/invoices")]
[Authorize]
public class InvoicesController : ControllerBase
{
    private readonly IInvoiceService _invoiceService;

    public InvoicesController(IInvoiceService invoiceService)
    {
        _invoiceService = invoiceService;
    }

    /// <summary>دریافت پیش‌فاکتور بر اساس شناسه.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(InvoiceDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<InvoiceDto>> GetById(int id, CancellationToken cancellationToken = default)
    {
        var invoice = await _invoiceService.GetByIdAsync(id, cancellationToken);
        if (invoice == null) return NotFound();
        return Ok(invoice);
    }

    /// <summary>دریافت پیش‌فاکتور بر اساس شناسه سفارش.</summary>
    [HttpGet("by-order/{orderId:int}")]
    [ProducesResponseType(typeof(InvoiceDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<InvoiceDto>> GetByOrder(int orderId, CancellationToken cancellationToken = default)
    {
        var invoice = await _invoiceService.GetByOrderAsync(orderId, cancellationToken);
        if (invoice == null) return NotFound();
        return Ok(invoice);
    }

    /// <summary>دریافت فاکتورهای کاربر جاری.</summary>
    [HttpGet("my")]
    [ProducesResponseType(typeof(IEnumerable<InvoiceDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<IEnumerable<InvoiceDto>>> GetMy(CancellationToken cancellationToken = default)
    {
        var invoices = await _invoiceService.GetMyInvoicesAsync(cancellationToken);
        return Ok(invoices);
    }

    // Batch 58 (PM-09): صدور دستی فاکتور و علامت‌گذاری «پرداخت‌شده» حذف شدند.
    // فاکتور هنگام پرداخت سفارش به‌صورت خودکار ساخته/پرداخت می‌شود؛ فقط خواندن می‌ماند.
}
