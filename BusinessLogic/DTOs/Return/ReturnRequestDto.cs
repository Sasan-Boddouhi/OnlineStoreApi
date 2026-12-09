using Application.Entities;

namespace BusinessLogic.DTOs.Return
{
    /// <summary>Batch 64 — نمای درخواست مرجوعی، مشتری‌پسند و بدون داده‌های داخلی فروشنده.</summary>
    public class ReturnRequestDto
    {
        public int ReturnRequestId { get; set; }
        public string ReturnNumber { get; set; } = string.Empty;
        public int OrderId { get; set; }
        public int OrderSellerGroupId { get; set; }
        public int SellerId { get; set; }
        public ReturnRequestStatus Status { get; set; }
        public string Reason { get; set; } = string.Empty;
        public DateTime RequestedAtUtc { get; set; }
        public DateTime? DecidedAtUtc { get; set; }
        public int? DecidedByUserId { get; set; }
        public string? DecisionNote { get; set; }
        public decimal RefundAmount { get; set; }

        /// <summary>سهم فروشنده از مرجوعی؛ فقط برای فروشنده/ادمین مقدار دارد و برای مشتری null است.</summary>
        public decimal? SellerClawbackAmount { get; set; }

        public DateTime? RefundRequestedAtUtc { get; set; }
        public DateTime? RefundedAtUtc { get; set; }
        public string? RefundReference { get; set; }
        public List<ReturnRequestItemDto> Items { get; set; } = new();
    }

    /// <summary>Batch 64 — یک قلم درخواست مرجوعی با snapshot نام کالا و مبالغ.</summary>
    public class ReturnRequestItemDto
    {
        public int ReturnRequestItemId { get; set; }
        public int OrderItemId { get; set; }
        public string? ProductName { get; set; }
        public string? VariantName { get; set; }
        public decimal Quantity { get; set; }
        public decimal RefundAmount { get; set; }

        /// <summary>سهم فروشنده از این قلم؛ فقط برای فروشنده/ادمین مقدار دارد.</summary>
        public decimal? SellerClawbackAmount { get; set; }

        public bool Restock { get; set; }
        public bool Restocked { get; set; }
    }
}