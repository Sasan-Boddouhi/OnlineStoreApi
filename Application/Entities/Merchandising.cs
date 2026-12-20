using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>Phase 17 (Batch 101) — کالکشن یا کمپین فروش (مثلاً «کالکشن بهاره»، «پیشنهاد شگفت‌انگیز»، «ست ابزار حرفه‌ای»).</summary>
[Table("ProductCollection")]
public class ProductCollection : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int ProductCollectionId { get; set; }

    [Required]
    [MaxLength(150)]
    public required string Title { get; set; }

    [Required]
    [MaxLength(150)]
    public required string Slug { get; set; }

    [MaxLength(1000)]
    public string? Description { get; set; }

    [MaxLength(500)]
    public string? BannerImageUrl { get; set; }

    public int SortOrder { get; set; }

    public DateTime? StartsAtUtc { get; set; }

    public DateTime? EndsAtUtc { get; set; }

    public bool IsActive { get; set; } = true;

    public virtual ICollection<ProductCollectionItem> Items { get; set; } = new HashSet<ProductCollectionItem>();
}

/// <summary>Phase 17 (Batch 101) — عضویت مرتب‌شدهٔ یک محصول در یک کالکشن/کمپین.</summary>
[Table("ProductCollectionItem")]
public class ProductCollectionItem : AuditableEntity
{
    public int ProductCollectionId { get; set; }

    [ForeignKey(nameof(ProductCollectionId))]
    public virtual ProductCollection Collection { get; set; } = null!;

    public int ProductId { get; set; }

    [ForeignKey(nameof(ProductId))]
    public virtual Product Product { get; set; } = null!;

    public int SortOrder { get; set; }
}

/// <summary>Phase 17 (Batch 101) — برچسب/نشان محصول (مثلاً «جدید»، «تولید ایران»، «ارسال فوری»، «پرفروش»).</summary>
[Table("ProductTag")]
public class ProductTag : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int ProductTagId { get; set; }

    [Required]
    [MaxLength(80)]
    public required string Name { get; set; }

    [Required]
    [MaxLength(100)]
    public required string Slug { get; set; }

    [MaxLength(20)]
    public string? ColorHex { get; set; }

    public bool IsActive { get; set; } = true;

    public virtual ICollection<ProductTagLink> ProductLinks { get; set; } = new HashSet<ProductTagLink>();
}

/// <summary>Phase 17 (Batch 101) — اتصال چندبه‌چند محصول و برچسب.</summary>
[Table("ProductTagLink")]
public class ProductTagLink : AuditableEntity
{
    public int ProductId { get; set; }

    [ForeignKey(nameof(ProductId))]
    public virtual Product Product { get; set; } = null!;

    public int ProductTagId { get; set; }

    [ForeignKey(nameof(ProductTagId))]
    public virtual ProductTag Tag { get; set; } = null!;
}

/// <summary>Phase 17 (Batch 101) — نوع ارتباط بین دو محصول.</summary>
public enum ProductRelationType
{
    /// <summary>کالای مشابه/مرتبط.</summary>
    Related = 0,

    /// <summary>فروش مکمل (مثلاً شلوار ست این پیراهن).</summary>
    CrossSell = 1,

    /// <summary>مدل بالاتر/حرفه‌ای‌تر.</summary>
    UpSell = 2,

    /// <summary>لوازم جانبی/مصرفی سازگار (مثلاً مته و باتری برای دریل).</summary>
    Accessory = 3
}

/// <summary>Phase 17 (Batch 101) — ارتباط دستی بین محصولات برای بخش «کالاهای مرتبط»، «ست پیشنهادی» و «لوازم جانبی».</summary>
[Table("ProductRelation")]
public class ProductRelation : AuditableEntity
{
    public int SourceProductId { get; set; }

    [ForeignKey(nameof(SourceProductId))]
    public virtual Product SourceProduct { get; set; } = null!;

    public int RelatedProductId { get; set; }

    [ForeignKey(nameof(RelatedProductId))]
    public virtual Product RelatedProduct { get; set; } = null!;

    public ProductRelationType RelationType { get; set; } = ProductRelationType.Related;

    public int SortOrder { get; set; }
}