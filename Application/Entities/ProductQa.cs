using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>Phase 17 (Batch 102) — پرسش کاربر روی صفحهٔ محصول (پس از تأیید به‌صورت عمومی نمایش داده می‌شود).</summary>
[Table("ProductQuestion")]
public class ProductQuestion : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int ProductQuestionId { get; set; }

    [Required]
    public int ProductId { get; set; }

    [ForeignKey(nameof(ProductId))]
    public virtual Product Product { get; set; } = null!;

    [Required]
    public int UserId { get; set; }

    [ForeignKey(nameof(UserId))]
    public virtual User User { get; set; } = null!;

    [Required]
    [MaxLength(1000)]
    public required string Body { get; set; }

    public ReviewStatus Status { get; set; } = ReviewStatus.Pending;

    public DateTime CreatedAtUtc { get; set; }

    public virtual ICollection<ProductAnswer> Answers { get; set; } = new HashSet<ProductAnswer>();
}

/// <summary>Phase 17 (Batch 102) — پاسخ به پرسش محصول (پاسخ فروشگاه/فروشنده دارای نشان رسمی <see cref="IsOfficial"/> است).</summary>
[Table("ProductAnswer")]
public class ProductAnswer : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int ProductAnswerId { get; set; }

    [Required]
    public int ProductQuestionId { get; set; }

    [ForeignKey(nameof(ProductQuestionId))]
    public virtual ProductQuestion Question { get; set; } = null!;

    [Required]
    public int UserId { get; set; }

    [ForeignKey(nameof(UserId))]
    public virtual User User { get; set; } = null!;

    [Required]
    [MaxLength(2000)]
    public required string Body { get; set; }

    /// <summary>true وقتی پاسخ توسط مدیر کاتالوگ، ادمین یا فروشندهٔ تأییدشده ثبت شده باشد.</summary>
    public bool IsOfficial { get; set; }

    public ReviewStatus Status { get; set; } = ReviewStatus.Pending;

    public int HelpfulCount { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}