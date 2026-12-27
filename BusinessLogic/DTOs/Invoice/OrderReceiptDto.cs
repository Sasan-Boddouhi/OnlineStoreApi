using Application.Entities;

namespace BusinessLogic.DTOs.Invoice;

/// <summary>
/// Batch 74 (N11 / FIN-08 / CEO-04): رسید غیررسمی سفارش با شمارهٔ ترتیبی، سرجمع/تخفیف/ارسال/مبلغ کل،
/// فیلدهای VAT حاضر ولی صفر تا تعیین قاعدهٔ حسابدار، وضعیت بازگشت وجه و تفکیک بسته‌های هر فروشنده.
/// </summary>
public class OrderReceiptDto
{
    public int ReceiptId { get; set; }
    public int InvoiceId { get; set; }
    public int OrderId { get; set; }
    public string OrderNumber { get; set; } = string.Empty;
    public string ReceiptNumber { get; set; } = string.Empty;
    public bool IsOfficialInvoice { get; set; }
    public DateTime IssuedAtUtc { get; set; }
    public decimal SubTotalAmount { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal ShippingAmount { get; set; }
    public decimal VatRate { get; set; }
    public decimal VatAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal CreditedAmount { get; set; }
    public OrderPaymentMethod PaymentMethod { get; set; }
    public decimal WalletAmountUsed { get; set; }
    public decimal GatewayPayableAmount { get; set; }
    public InvoiceStatus Status { get; set; }
    public DateTime? PaidAtUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
    public DateTime? CreditedAtUtc { get; set; }
    public string? CancellationOrCreditReason { get; set; }
    public string? PaymentReference { get; set; }
    public List<OrderReceiptGroupDto> Groups { get; set; } = new();
}

public class OrderReceiptGroupDto
{
    public int OrderSellerGroupId { get; set; }
    public int SellerId { get; set; }
    public string SellerStoreName { get; set; } = string.Empty;
    public decimal SubTotal { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal ShippingAmount { get; set; }
    public decimal VatRate { get; set; }
    public decimal VatAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public List<OrderReceiptItemDto> Items { get; set; } = new();
}

public class OrderReceiptItemDto
{
    public int OrderItemId { get; set; }
    public int ProductId { get; set; }
    public int? VariantId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? VariantName { get; set; }
    public decimal Quantity { get; set; }
    public decimal ReturnedQuantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal TotalPrice { get; set; }
}