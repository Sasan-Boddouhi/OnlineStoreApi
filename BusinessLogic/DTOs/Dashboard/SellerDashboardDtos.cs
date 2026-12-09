using Application.Entities;

namespace BusinessLogic.DTOs.Dashboard
{
    /// <summary>Phase 7 — خلاصه فروش یک فروشنده در یک بازهٔ زمانی.</summary>
    public class SellerSalesSummaryDto
    {
        public int SellerId { get; set; }
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }

        /// <summary>جمع مبلغ فروش (SubTotal گروه‌های فروشنده).</summary>
        public decimal TotalSales { get; set; }

        /// <summary>تعداد سفارش‌های متمایز.</summary>
        public int TotalOrders { get; set; }

        /// <summary>جمع کمیسیون پلتفرم روی این فروش.</summary>
        public decimal CommissionPaid { get; set; }

        /// <summary>آنچه پس از کسر کمیسیون به فروشنده می‌رسد.</summary>
        public decimal NetEarnings { get; set; }

        /// <summary>Phase 8 (R37): مبلغی که تسویه شده و به فروشنده پرداخت شده است.</summary>
        public decimal PaidEarnings { get; set; }

        /// <summary>Phase 8 (R37): مبلغی که تسویه‌اش ثبت شده ولی هنوز پرداخت نشده.</summary>
        public decimal PendingPayouts { get; set; }

        /// <summary>
        /// Batch 44 (F-09): خالص قابل واریزِ تسویه‌های در انتظار = PendingPayouts − بدهی باز (نه کمتر از صفر).
        /// </summary>
        public decimal PendingPayoutsNet { get; set; }

        /// <summary>Batch 44 (F-09): بدهی بازِ فروشنده (بازپس‌گیری مرجوعی‌ها) که از تسویه‌های بعدی کسر می‌شود.</summary>
        public decimal OutstandingDebt { get; set; }
    }

    /// <summary>Phase 7 — پرفروش‌ترین واریانت‌های یک فروشنده.</summary>
    public class TopProductDto
    {
        public int VariantId { get; set; }
        public int ProductId { get; set; }
        public string ProductName { get; set; } = null!;
        public string? VariantName { get; set; }
        public decimal QuantitySold { get; set; }
        public decimal Revenue { get; set; }
    }

    /// <summary>Phase 7 — آخرین آیتم‌های سفارش دریافت‌شده توسط فروشنده.</summary>
    public class SellerRecentOrderDto
    {
        public int OrderId { get; set; }
        public int OrderItemId { get; set; }
        public DateTime OrderDate { get; set; }
        public OrderStatus OrderStatus { get; set; }
        public string ProductName { get; set; } = null!;
        public string? VariantName { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal LineTotal { get; set; }
    }

    /// <summary>M7.10 — جزئیات سفارش برای پردازش و ارسال توسط فروشنده.</summary>
    public class SellerOrderDetailsDto
    {
        public int OrderId { get; set; }
        public int OrderSellerGroupId { get; set; }
        public DateTime OrderDate { get; set; }
        public OrderStatus OrderStatus { get; set; }
        public SellerGroupStatus GroupStatus { get; set; }
        public string ShippingFullName { get; set; } = null!;
        public string ShippingAddress { get; set; } = null!;
        public string ShippingPhoneNumber { get; set; } = null!;
        public decimal SubTotal { get; set; }
        public decimal CommissionAmount { get; set; }
        public decimal SellerPayable { get; set; }
        public string? TrackingNumber { get; set; }
        public string? CarrierName { get; set; }
        public DateTime? ShippedAtUtc { get; set; }
        public List<SellerOrderItemDto> Items { get; set; } = new();
    }

    public class SellerOrderItemDto
    {
        public int OrderItemId { get; set; }
        public int ProductId { get; set; }
        public int? VariantId { get; set; }
        public int ListingId { get; set; }
        public string ProductName { get; set; } = null!;
        public string? VariantName { get; set; }
        public string? ProductImageUrl { get; set; }
        public decimal Quantity { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal TotalPrice { get; set; }
    }

    public class ShipSellerGroupRequest
    {
        public string? CarrierName { get; set; }
        public string? TrackingNumber { get; set; }
    }
}