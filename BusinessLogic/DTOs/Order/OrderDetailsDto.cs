using BusinessLogic.DTOs.OrderItem;
using System.Collections.Generic;

namespace BusinessLogic.DTOs.Order
{
    public class OrderDetailsDto : OrderDto
    {
        public List<OrderItemDto> Items { get; set; } = new();
        public string? InvoiceNumber { get; set; }
        public bool IsPaid { get; set; }

        // ---------------- Batch 62 (PM-01): قرارداد جزئیات سفارش ----------------

        /// <summary>بسته‌های فروشنده (هر فروشنده یک گروه) با اقلام همان بسته.</summary>
        public List<OrderGroupDto> Groups { get; set; } = new();

        /// <summary>پرداخت سفارش؛ null اگر هنوز پرداختی آغاز نشده باشد.</summary>
        public OrderPaymentDto? Payment { get; set; }

        public bool CanCancel { get; set; }
        public bool CanRequestReturn { get; set; }

        /// <summary>مهلت مرجوعی (۷ روز پس از تحویل آخرین بسته)؛ null تا تحویل.</summary>
        public DateTime? ReturnDeadlineUtc { get; set; }
    }
}
