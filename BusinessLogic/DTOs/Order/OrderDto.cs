using Application.Entities;
using System;

namespace BusinessLogic.DTOs.Order
{
    public class OrderDto
    {
        public int OrderId { get; set; }

        /// <summary>Batch 62: شمارهٔ خوانای یکتا.</summary>
        public string OrderNumber { get; set; } = string.Empty;

        public DateTime OrderDate { get; set; }
        public decimal TotalAmount { get; set; }
        public OrderStatus Status { get; set; }
        public string ShippingFullName { get; set; } = null!;
        public string ShippingAddress { get; set; } = null!;
        public string ShippingPhoneNumber { get; set; } = null!;
        public string? ShippingProvince { get; set; }
        public string? ShippingCity { get; set; }
        public string? ShippingPostalCode { get; set; }
        public string? CustomerNote { get; set; }
        public DateTime? PaidAtUtc { get; set; }
        public DateTime? CancelledAtUtc { get; set; }
        public decimal ShippingCost { get; set; }
        public decimal DiscountAmount { get; set; }
        /// <summary>Phase 17 (Batch 105): مبلغ پرداخت‌شده از اعتبار کیف پول.</summary>
        public decimal WalletAmountUsed { get; set; }
        /// <summary>Phase 17 (Batch 105): مبلغ قابل پرداخت از درگاه بانکی.</summary>
        public decimal GatewayPayableAmount { get; set; }
        /// <summary>Phase 17 (Batch 108): روش پرداخت انتخاب‌شده برای سفارش.</summary>
        public OrderPaymentMethod PaymentMethod { get; set; }
        /// <summary>Phase 17 (Batch 108): شماره پیگیری فیش واریز کارت‌به‌کارت.</summary>
        public string? BankTransferReceiptReference { get; set; }
        /// <summary>Phase 17 (Batch 108): نشانی تصویر فیش واریز کارت‌به‌کارت.</summary>
        public string? BankTransferReceiptUrl { get; set; }
        /// <summary>Phase 17 (Batch 108): زمان ارسال فیش کارت‌به‌کارت.</summary>
        public DateTime? BankTransferSubmittedAtUtc { get; set; }
    }
}