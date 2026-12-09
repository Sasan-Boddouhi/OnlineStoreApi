using System;
using Application.Entities;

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
    }
}
