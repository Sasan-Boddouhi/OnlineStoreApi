using Application.Entities;
using System;

namespace BusinessLogic.DTOs.Order;

/// <summary>Phase 17 (Batch 105): یک رویداد در خط زمانی تغییر وضعیت سفارش.</summary>
public sealed class OrderStatusHistoryDto
{
    public long OrderStatusHistoryId { get; set; }
    public int OrderId { get; set; }
    public OrderStatus? FromStatus { get; set; }
    public OrderStatus ToStatus { get; set; }
    public string? Note { get; set; }
    public DateTime ChangedAtUtc { get; set; }
}