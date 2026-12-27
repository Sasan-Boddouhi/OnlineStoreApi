namespace BusinessLogic.DTOs.Analytics;

/// <summary>Phase 17 (Batch 100) — نمای کلی تحلیلی و عملیاتی فروشگاه برای داشبورد ادمین.</summary>
public sealed class AdminAnalyticsOverviewDto
{
    public DateTime FromUtc { get; set; }
    public DateTime ToUtc { get; set; }

    public int TotalOrders { get; set; }
    public int PaidOrders { get; set; }
    public int PendingOrders { get; set; }
    public int ShippedOrders { get; set; }
    public int DeliveredOrders { get; set; }
    public int CancelledOrders { get; set; }
    public int ReturnedOrders { get; set; }

    public decimal GrossSalesRial { get; set; }
    public decimal DiscountsTotalRial { get; set; }
    public decimal ShippingTotalRial { get; set; }
    public decimal RefundsTotalRial { get; set; }
    public decimal NetRevenueRial { get; set; }
    public decimal AverageOrderValueRial { get; set; }

    public int NewCustomersCount { get; set; }
    public int ActiveProductsCount { get; set; }
    public int LowStockCount { get; set; }

    public PendingOperationsSummaryDto PendingOperations { get; set; } = new();
}

/// <summary>تعداد کارهای در انتظار اقدام در پنل ادمین (صندوق عملیات).</summary>
public sealed class PendingOperationsSummaryDto
{
    public int PendingReturnRequests { get; set; }
    public int PendingProductReviews { get; set; }
    public int PendingSellerReviews { get; set; }
    /// <summary>Phase 17 (Batch 107): پرسش‌های مشتریان در صف تأیید.</summary>
    public int PendingProductQuestions { get; set; }
    public int PendingSellerKyc { get; set; }
    public int PendingPayouts { get; set; }
    public int FailedOutboxMessages { get; set; }
}

/// <summary>نقطهٔ روزانه برای نمودار فروش و سفارش در بازهٔ زمانی.</summary>
public sealed class DailySalesPointDto
{
    public DateTime DateUtc { get; set; }
    public int OrdersCount { get; set; }
    public decimal GrossSalesRial { get; set; }
    public decimal DiscountsTotalRial { get; set; }
    public decimal ShippingTotalRial { get; set; }
}

/// <summary>محصولات پرفروش فروشگاه در بازهٔ زمانی.</summary>
public sealed class AdminTopProductDto
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public decimal QuantitySold { get; set; }
    public decimal RevenueRial { get; set; }
    public int OrderCount { get; set; }
}

/// <summary>کالاهای کم‌موجودی یا ناموجود برای هشدار شارژ انبار.</summary>
public sealed class LowStockItemDto
{
    public int ListingId { get; set; }
    public int VariantId { get; set; }
    public string? VariantName { get; set; }
    public string? Sku { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public int SellerId { get; set; }
    public string SellerStoreName { get; set; } = string.Empty;
    public int WarehouseId { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public decimal AvailableQuantity { get; set; }
    public decimal MinimumStock { get; set; }
}