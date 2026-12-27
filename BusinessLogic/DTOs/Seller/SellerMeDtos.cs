using Application.Entities;

namespace BusinessLogic.DTOs.Seller
{
    /// <summary>Batch 65 — یک بستهٔ سفارش از دید فروشندهٔ جاری (بدون داده‌های شخصی مشتری).</summary>
    public class SellerOrderDto
    {
        public int OrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public DateTime OrderDate { get; set; }
        public OrderStatus OrderStatus { get; set; }
        public int OrderSellerGroupId { get; set; }
        public SellerGroupStatus GroupStatus { get; set; }

        /// <summary>جمع اقلام این بسته پیش از تخفیف و ارسال.</summary>
        public decimal SubTotal { get; set; }

        public decimal CommissionAmount { get; set; }
        public decimal ShippingAmount { get; set; }

        /// <summary>سهم فروشنده از این بسته (پس از تخفیف فروشنده و کمیسیون، به‌علاوهٔ ارسال).</summary>
        public decimal SellerPayable { get; set; }

        public int ItemCount { get; set; }
        public string? CarrierName { get; set; }
        public string? TrackingNumber { get; set; }
        public DateTime? ShippedAtUtc { get; set; }
        public DateTime? DeliveredAtUtc { get; set; }
    }

    /// <summary>Batch 65 — بدهی بازپس‌گیری فروشنده (مرجوعی/لغو پس از تسویه).</summary>
    public class SellerDebtDto
    {
        public int SellerDebtId { get; set; }
        public decimal OriginalAmount { get; set; }
        public decimal SettledAmount { get; set; }
        public decimal RemainingAmount { get; set; }
        public bool IsSettled { get; set; }
        public DateTime? SettledAtUtc { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public string Reason { get; set; } = string.Empty;

        /// <summary>Batch 64: بستهٔ سفارشی که این بدهی از مرجوعی آن آمده است.</summary>
        public int? OrderSellerGroupId { get; set; }
    }

    /// <summary>
    /// Batch 65 — صورت‌حساب فروشنده برای یک بازه. اعداد «درآمد» بر مبنای بسته‌های تحویل‌شده در بازه‌اند؛
    /// بدهی‌های باز و تسویه‌های در انتظار وضعیت لحظهٔ جاری‌اند.
    /// </summary>
    public class SellerStatementDto
    {
        public int SellerId { get; set; }
        public DateTime? FromUtc { get; set; }
        public DateTime? ToUtc { get; set; }
        public DateTime GeneratedAtUtc { get; set; }

        /// <summary>جمع SubTotal بسته‌های تحویل‌شده در بازه.</summary>
        public decimal GrossSales { get; set; }

        /// <summary>کمیسیون پلتفرم روی همان فروش.</summary>
        public decimal Commission { get; set; }

        /// <summary>هزینهٔ ارسالی که به فروشنده بستانکار شده است.</summary>
        public decimal ShippingCredited { get; set; }

        /// <summary>سهم فروشنده از فروش بازه (SellerPayable).</summary>
        public decimal SellerEarnings { get; set; }

        public int DeliveredOrders { get; set; }

        /// <summary>جمع مبلغ واریزشده به فروشنده در بازه (NetAmount تسویه‌های Paid).</summary>
        public decimal PayoutsPaid { get; set; }

        public int PaidPayouts { get; set; }

        /// <summary>جمع مبلغ تسویه‌های در انتظار (وضعیت لحظهٔ جاری).</summary>
        public decimal PendingPayouts { get; set; }

        /// <summary>Batch 65/64: جمع خالص تسویه‌های در انتظار پس از کسر بدهی‌های باز (همان پیش‌نمایش payouts/my).</summary>
        public decimal PendingPayoutsNet { get; set; }

        /// <summary>بخشی از تسویه‌های در انتظار که بابت بدهی کسر می‌شود.</summary>
        public decimal PendingPayoutDebtOffset { get; set; }

        /// <summary>
        /// تسویه‌های مرتبط با بازه (پرداخت‌شده در بازه یا قابل پرداخت در بازه) با تاریخ نگه‌داشت،
        /// خالص و کسر بدهی؛ حداکثر ۱۰۰ ردیف آخر (فهرست کامل از <c>seller-payouts/my</c>).
        /// </summary>
        public IReadOnlyList<BusinessLogic.DTOs.Payout.SellerPayoutDto> Payouts { get; set; }
            = Array.Empty<BusinessLogic.DTOs.Payout.SellerPayoutDto>();

        /// <summary>بدهی‌های ایجادشده در بازه (بازپس‌گیری مرجوعی/لغو).</summary>
        public decimal DebtsCreated { get; set; }

        /// <summary>باقی‌ماندهٔ بدهی‌های باز (وضعیت لحظهٔ جاری).</summary>
        public decimal OpenDebt { get; set; }
    }
}