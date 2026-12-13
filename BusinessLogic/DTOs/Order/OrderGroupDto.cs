using Application.Entities;
using System;

namespace BusinessLogic.DTOs.Order
{
    public class OrderGroupDto
    {
        public int OrderSellerGroupId { get; set; }
        public int SellerId { get; set; }
        public string SellerName { get; set; } = string.Empty;
        public SellerGroupStatus Status { get; set; }
        public string? CarrierName { get; set; }
        public string? TrackingNumber { get; set; }
        public DateTime? ShippedAtUtc { get; set; }
        public DateTime? DeliveredAtUtc { get; set; }
        public decimal ShippingAmount { get; set; }
        public decimal SubTotal { get; set; }
        public System.Collections.Generic.List<BusinessLogic.DTOs.OrderItem.OrderItemDto> Items { get; set; } = new();
    }

    /// <summary>Batch 62: پرداخت سفارش برای نمای جزئیات مشتری (وضعیت، زمان پرداخت، مرجع).</summary>
    public class OrderPaymentDto
    {
        public int PaymentId { get; set; }
        public PaymentState State { get; set; }
        public DateTime? PaidAtUtc { get; set; }
        public string? Reference { get; set; }
    }
}