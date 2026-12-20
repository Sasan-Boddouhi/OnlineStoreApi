using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>
/// Phase 17 (Batch 103) — تعرفهٔ استانی روش ارسال.
/// اجازه می‌دهد هزینهٔ پایه، نرخ هر کیلوگرم، زمان تحویل یا در دسترس بودن یک روش ارسال به‌تفکیک استان تعیین شود.
/// </summary>
[Table("ShippingMethodZone")]
public class ShippingMethodZone : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int ShippingMethodZoneId { get; set; }

    [Required]
    public int ShippingMethodId { get; set; }

    [ForeignKey(nameof(ShippingMethodId))]
    public virtual ShippingMethod ShippingMethod { get; set; } = null!;

    [Required]
    public int ProvinceId { get; set; }

    [ForeignKey(nameof(ProvinceId))]
    public virtual Province Province { get; set; } = null!;

    [Column(TypeName = "decimal(18,2)")]
    public decimal BaseCost { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal CostPerKg { get; set; }

    public int EstimatedDays { get; set; } = 3;

    public bool IsAvailable { get; set; } = true;
}