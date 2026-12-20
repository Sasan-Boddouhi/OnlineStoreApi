using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>
/// Phase 17 (Batch 105) — تاریخچهٔ خط زمانی تغییر وضعیت سفارش برای ردیابی مشتری و پشتیبانی.
/// </summary>
[Table("OrderStatusHistory")]
public class OrderStatusHistory
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long OrderStatusHistoryId { get; set; }

    [Required]
    public int OrderId { get; set; }

    [ForeignKey(nameof(OrderId))]
    public virtual Order Order { get; set; } = null!;

    public OrderStatus? FromStatus { get; set; }

    public OrderStatus ToStatus { get; set; }

    public int? ChangedByUserId { get; set; }

    [MaxLength(500)]
    public string? Note { get; set; }

    public DateTime ChangedAtUtc { get; set; }
}