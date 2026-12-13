using Application.Common.Helpers;
using Application.Exceptions;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Linq;

namespace Application.Entities
{
    [Table("Invoice")]
    public class Invoice : AuditableEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int InvoiceId { get; set; }

        [Required]
        public int OrderId { get; set; }

        [ForeignKey(nameof(OrderId))]
        public virtual Order Order { get; set; } = null!;

        [Required, MaxLength(50)]
        public string InvoiceNumber { get; set; } = null!;

        /// <summary>Batch 74 (N11): شمارهٔ ترتیبی برگرفته از SQL sequence برای رسیدهای تازه.</summary>
        public long? ReceiptSequenceNumber { get; set; }

        public DateTime InvoiceDate { get; set; } = DateTime.UtcNow;

        [Column(TypeName = "decimal(18,2)")]
        public decimal SubTotalAmount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal TaxAmount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal DiscountAmount { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal ShippingAmount { get; set; } = 0m;

        /// <summary>Batch 74 (N11): نرخ VAT (٪)؛ تا تعیین قاعدهٔ حسابدار صفر می‌ماند.</summary>
        [Column(TypeName = "decimal(5,2)")]
        public decimal VatRate { get; set; } = 0m;

        /// <summary>Batch 74 (N11): مبلغ VAT به ریال؛ تا تعیین قاعدهٔ حسابدار صفر می‌ماند.</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal VatAmount { get; set; } = 0m;

        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalAmount { get; set; }

        /// <summary>Batch 74 (N11): در لانچ همیشه false (رسید غیررسمی، نه فاکتور مالیاتی رسمی).</summary>
        public bool IsOfficialInvoice { get; set; } = false;

        /// <summary>مبلغ بستانکار/برگشت‌داده‌شده در مرجوعی یا برگشت وجه (ریال کامل).</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal CreditedAmount { get; private set; } = 0m;

        public InvoiceStatus Status { get; private set; } = InvoiceStatus.Unpaid;

        public DateTime? PaidDate { get; private set; }

        public DateTime? CancelledAtUtc { get; private set; }

        public DateTime? CreditedAtUtc { get; private set; }

        [MaxLength(500)]
        public string? CancellationOrCreditReason { get; private set; }

        public virtual ICollection<Payment> Payments { get; set; } = new HashSet<Payment>();

        public static string FormatReceiptNumber(long sequenceNumber) => $"RCP-{sequenceNumber:D8}";

        public static (decimal SubTotal, decimal Discount, decimal Shipping, decimal VatRate, decimal VatAmount, decimal Total) ComputeOrderTotals(Order order)
        {
            ArgumentNullException.ThrowIfNull(order);

            var discount = order.DiscountAmount;
            var shipping = order.ShippingCost;
            var subTotal = order.OrderItems.Count > 0
                ? order.OrderItems.Sum(i => RialMoney.LineTotal(i.Quantity, i.UnitPrice))
                : Math.Max(0m, order.TotalAmount + discount - shipping);

            const decimal vatRate = 0m;
            const decimal vatAmount = 0m;
            var total = Math.Max(0m, subTotal - discount + shipping + vatAmount);
            return (subTotal, discount, shipping, vatRate, vatAmount, total);
        }

        public static Invoice CreateReceipt(Order order, long sequenceNumber, DateTime issuedAtUtc)
        {
            var (subTotal, discount, shipping, vatRate, vatAmount, total) = ComputeOrderTotals(order);
            return new Invoice
            {
                OrderId = order.OrderId,
                InvoiceNumber = FormatReceiptNumber(sequenceNumber),
                ReceiptSequenceNumber = sequenceNumber,
                InvoiceDate = issuedAtUtc,
                SubTotalAmount = subTotal,
                DiscountAmount = discount,
                ShippingAmount = shipping,
                VatRate = vatRate,
                VatAmount = vatAmount,
                TaxAmount = vatAmount,
                TotalAmount = total,
                IsOfficialInvoice = false
            };
        }

        public void MarkAsPaid(DateTime? paidAtUtc = null)
        {
            if (Status is InvoiceStatus.Cancelled or InvoiceStatus.Credited)
                return;

            Status = InvoiceStatus.Paid;
            PaidDate ??= paidAtUtc ?? DateTime.UtcNow;
        }

        public void MarkCancelled(DateTime cancelledAtUtc, string? reason = null)
        {
            if (Status == InvoiceStatus.Cancelled)
                return;

            if (Status is InvoiceStatus.Paid or InvoiceStatus.Credited)
            {
                CreditRemaining(cancelledAtUtc, reason);
                return;
            }

            Status = InvoiceStatus.Cancelled;
            CancelledAtUtc ??= cancelledAtUtc;
            var trimmed = TrimReason(reason);
            if (trimmed is not null)
                CancellationOrCreditReason = trimmed;
        }

        public void ApplyCredit(decimal creditAmount, DateTime creditedAtUtc, string? reason = null)
        {
            if (creditAmount < 0m)
                throw new BusinessRuleViolationException("Credit amount cannot be negative.", "INVALID_CREDIT_AMOUNT");

            if (Status == InvoiceStatus.Cancelled)
                return;

            if (Status is InvoiceStatus.Unpaid or InvoiceStatus.Overdue && creditAmount <= 0m)
            {
                MarkCancelled(creditedAtUtc, reason);
                return;
            }

            CreditedAmount = Math.Min(TotalAmount, CreditedAmount + creditAmount);
            CreditedAtUtc = creditedAtUtc;
            Status = InvoiceStatus.Credited;
            var trimmed = TrimReason(reason);
            if (trimmed is not null)
                CancellationOrCreditReason = trimmed;
        }

        public void CreditRemaining(DateTime creditedAtUtc, string? reason = null)
        {
            if (Status is InvoiceStatus.Unpaid or InvoiceStatus.Overdue)
            {
                MarkCancelled(creditedAtUtc, reason);
                return;
            }

            var remaining = Math.Max(0m, TotalAmount - CreditedAmount);
            if (Status == InvoiceStatus.Credited && remaining == 0m)
                return;

            ApplyCredit(remaining, creditedAtUtc, reason);
        }

        private static string? TrimReason(string? reason)
        {
            if (string.IsNullOrWhiteSpace(reason))
                return null;
            var trimmed = reason.Trim();
            return trimmed.Length <= 500 ? trimmed : trimmed[..500];
        }
    }

    public enum InvoiceStatus
    {
        Unpaid = 0,
        Paid = 1,
        Overdue = 2,
        Cancelled = 3,
        Credited = 4
    }
}