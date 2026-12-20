using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>
/// Phase 17 (Batch 103) — قیمت‌گذاری پلکانی (عمده‌فروشی / B2B) روی یک پیشنهاد فروش.
/// با رسیدن تعداد سفارش به <see cref="MinQuantity"/> یا بیشتر، قیمت واحد برابر <see cref="UnitPrice"/> می‌شود.
/// </summary>
[Table("SellerProductPriceTier")]
public class SellerProductPriceTier : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int SellerProductPriceTierId { get; set; }

    [Required]
    public int ListingId { get; set; }

    [ForeignKey(nameof(ListingId))]
    public virtual SellerProduct Listing { get; set; } = null!;

    [Column(TypeName = "decimal(18,2)")]
    public decimal MinQuantity { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    public decimal UnitPrice { get; set; }
}