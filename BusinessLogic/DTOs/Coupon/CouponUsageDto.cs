using Application.Entities;

namespace BusinessLogic.DTOs.Coupon
{
    /// <summary>Batch 66 — یک سفارش که از این کد تخفیف استفاده کرده است.</summary>
    public class CouponUsageDto
    {
        public int OrderId { get; set; }
        public string OrderNumber { get; set; } = string.Empty;
        public DateTime OrderDate { get; set; }
        public OrderStatus Status { get; set; }
        public int CustomerId { get; set; }

        /// <summary>تخفیف اعمال‌شده روی این سفارش.</summary>
        public decimal DiscountAmount { get; set; }

        /// <summary>مبلغ نهایی سفارش پس از تخفیف و ارسال.</summary>
        public decimal TotalAmount { get; set; }
    }
}