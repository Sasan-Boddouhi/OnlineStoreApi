using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>Phase 16 (Batch 98) — قلم ذخیره‌شده در فهرست علاقه‌مندی‌های کاربر.</summary>
[Table("WishlistItem")]
public class WishlistItem : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int WishlistItemId { get; set; }

    [Required]
    public int UserId { get; set; }

    [ForeignKey(nameof(UserId))]
    public virtual User User { get; set; } = null!;

    [Required]
    public int ProductId { get; set; }

    [ForeignKey(nameof(ProductId))]
    public virtual Product Product { get; set; } = null!;

    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>
/// Phase 16 (Batch 98) — اشتراک اطلاع‌رسانی موجودشدن واریانت («موجود شد خبرم کن»).
/// هنگام بازگشت موجودی از ۰ به بیشتر از ۰، پیامک از راه Transactional Outbox ثبت می‌شود.
/// </summary>
[Table("StockAlertSubscription")]
public class StockAlertSubscription : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int StockAlertSubscriptionId { get; set; }

    public int? UserId { get; set; }

    [ForeignKey(nameof(UserId))]
    public virtual User? User { get; set; }

    [Required]
    [MaxLength(20)]
    public required string PhoneNumber { get; set; }

    [Required]
    public int VariantId { get; set; }

    [ForeignKey(nameof(VariantId))]
    public virtual ProductVariant Variant { get; set; } = null!;

    public DateTime CreatedAtUtc { get; set; }

    /// <summary>null یعنی در انتظار موجودشدن؛ پس از ثبت پیامک در Outbox پر می‌شود.</summary>
    public DateTime? NotifiedAtUtc { get; set; }
}