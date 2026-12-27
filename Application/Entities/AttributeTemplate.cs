using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>Phase 16 (Batch 96) — نوع دادهٔ یک ویژگی در قالب دسته‌بندی.</summary>
public enum AttributeDataType
{
    Text = 0,
    Number = 1,
    Boolean = 2,
    Select = 3,
    MultiSelect = 4,
    ColorSwatch = 5
}

/// <summary>
/// Phase 16 (Batch 96) — تعریف سراسری یک ویژگی قابل استفاده در هر صنف
/// (مثلاً سایز، رنگ، جنس پارچه برای پوشاک؛ توان، ولتاژ، گشتاور، گارانتی برای ابزارآلات).
/// </summary>
[Table("AttributeDefinition")]
public class AttributeDefinition : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int AttributeDefinitionId { get; set; }

    /// <summary>کد ماشینی یکتا و پایدار (مانند size، color، wattage) برای فیلتر و URL.</summary>
    [Required]
    [MaxLength(64)]
    public required string Code { get; set; }

    [Required]
    [MaxLength(120)]
    public required string DisplayName { get; set; }

    public AttributeDataType DataType { get; set; } = AttributeDataType.Text;

    /// <summary>واحد اختیاری برای نمایش (مثلاً وات، ولت، سانتی‌متر، گرم).</summary>
    [MaxLength(30)]
    public string? Unit { get; set; }

    /// <summary>آیا این ویژگی در فیلترهای جانبی (Faceted Search) نمایش داده شود؟</summary>
    public bool IsFilterable { get; set; } = true;

    /// <summary>آیا محور تنوع (Variant Axis) مانند رنگ یا سایز است، یا صرفاً مشخصهٔ فنی محصول؟</summary>
    public bool IsVariantAxis { get; set; }

    /// <summary>آیا مقدار این ویژگی در جست‌وجوی متنی لحاظ شود؟</summary>
    public bool IsSearchable { get; set; }

    public int DisplayOrder { get; set; }

    public bool IsActive { get; set; } = true;

    public virtual ICollection<AttributeOption> Options { get; set; } = new HashSet<AttributeOption>();
    public virtual ICollection<CategoryAttribute> CategoryAttributes { get; set; } = new HashSet<CategoryAttribute>();
    public virtual ICollection<ProductSpecValue> ProductSpecValues { get; set; } = new HashSet<ProductSpecValue>();
}

/// <summary>Phase 16 (Batch 96) — گزینه‌های مجاز برای ویژگی‌های Select / MultiSelect / ColorSwatch.</summary>
[Table("AttributeOption")]
public class AttributeOption : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int AttributeOptionId { get; set; }

    [Required]
    public int AttributeDefinitionId { get; set; }

    [ForeignKey(nameof(AttributeDefinitionId))]
    public virtual AttributeDefinition AttributeDefinition { get; set; } = null!;

    [Required]
    [MaxLength(100)]
    public required string Value { get; set; }

    [Required]
    [MaxLength(150)]
    public required string DisplayLabel { get; set; }

    /// <summary>کد رنگ هگز (مثلاً #111827) برای ویژگی‌های ColorSwatch.</summary>
    [MaxLength(20)]
    public string? ColorHex { get; set; }

    public int DisplayOrder { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// Phase 16 (Batch 96) — اتصال ویژگی به یک دسته‌بندی با قابلیت ارث‌بری به زیرشاخه‌ها.
/// </summary>
[Table("CategoryAttribute")]
public class CategoryAttribute : AuditableEntity
{
    public int CategoryId { get; set; }

    [ForeignKey(nameof(CategoryId))]
    public virtual ProductCategory Category { get; set; } = null!;

    public int AttributeDefinitionId { get; set; }

    [ForeignKey(nameof(AttributeDefinitionId))]
    public virtual AttributeDefinition AttributeDefinition { get; set; } = null!;

    public bool IsRequired { get; set; }

    public bool InheritToChildren { get; set; } = true;

    public int DisplayOrder { get; set; }
}

/// <summary>
/// Phase 16 (Batch 96) — مقدار مشخصات فنی در سطح محصول (جدول مشخصات + فیلتر جانبی).
/// برای ویژگی‌های MultiSelect می‌توان چند ردیف با <see cref="AttributeOptionId"/>های متفاوت ذخیره کرد.
/// </summary>
[Table("ProductSpecValue")]
public class ProductSpecValue : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int ProductSpecValueId { get; set; }

    [Required]
    public int ProductId { get; set; }

    [ForeignKey(nameof(ProductId))]
    public virtual Product Product { get; set; } = null!;

    [Required]
    public int AttributeDefinitionId { get; set; }

    [ForeignKey(nameof(AttributeDefinitionId))]
    public virtual AttributeDefinition AttributeDefinition { get; set; } = null!;

    public int? AttributeOptionId { get; set; }

    [ForeignKey(nameof(AttributeOptionId))]
    public virtual AttributeOption? AttributeOption { get; set; }

    [MaxLength(500)]
    public string? TextValue { get; set; }

    [Column(TypeName = "decimal(18,4)")]
    public decimal? NumberValue { get; set; }

    public bool? BoolValue { get; set; }
}