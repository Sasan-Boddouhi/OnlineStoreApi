using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities
{
    /// <summary>
    /// پیشنهاد فروش یک محصول توسط یک فروشنده (Phase 2). نام کلاس «SellerProduct»، مفهوم «Listing».
    ///
    /// ⚠️ ستون Stock ندارد (D1): موجودی همیشه در Inventory است.
    /// ⚠️ Price اینجا مرجع قیمت سفارش است (D2)؛ Product.Price فقط قیمت نمایشی/پیش‌فرض است.
    /// </summary>
    [Table("SellerProduct")]
    public class SellerProduct : AuditableEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int ListingId { get; set; }

        [Required]
        public int SellerId { get; set; }

        [ForeignKey(nameof(SellerId))]
        public virtual Seller Seller { get; set; } = null!;

        /// <summary>
        /// Phase 6: Listing به واریانت وصل است، نه به محصول.
        /// فروشنده «۲۵۶ گیگ مشکی» را می‌فروشد، نه «گوشی» را به‌طور کلی.
        /// </summary>
        [Required]
        public int VariantId { get; set; }

        [ForeignKey(nameof(VariantId))]
        public virtual ProductVariant Variant { get; set; } = null!;

        [Required]
        [Column(TypeName = "decimal(18,2)")]
        public decimal Price { get; set; }

        /// <summary>Phase 16 (Batch 97): قیمت خط‌خورده (پیش از تخفیف). وقتی از <see cref="Price"/> بیشتر باشد درصد تخفیف نمایش داده می‌شود.</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal? CompareAtPrice { get; set; }

        /// <summary>زمان شروع تخفیف زمان‌بندی‌شده (اختیاری، UTC).</summary>
        public DateTime? SaleStartsAtUtc { get; set; }

        /// <summary>زمان پایان تخفیف زمان‌بندی‌شده (اختیاری، UTC).</summary>
        public DateTime? SaleEndsAtUtc { get; set; }

        public SellerProductStatus Status { get; set; } = SellerProductStatus.Draft;

        public virtual ICollection<Inventory> Inventories { get; set; } = new HashSet<Inventory>();
        public virtual ICollection<OrderItem> OrderItems { get; set; } = new HashSet<OrderItem>();
        public virtual ICollection<CartItem> CartItems { get; set; } = new HashSet<CartItem>();

        /// <summary>Phase 17 (Batch 103): پلکان‌های قیمت‌گذاری عمده‌فروشی برای این پیشنهاد فروش.</summary>
        public virtual ICollection<SellerProductPriceTier> PriceTiers { get; set; } = new HashSet<SellerProductPriceTier>();

        /// <summary>
        /// قیمت واحد مؤثر با در نظر گرفتن پلکان‌های قیمت عمده‌فروشی.
        /// بالاترین <see cref="SellerProductPriceTier.MinQuantity"/> که از <paramref name="quantity"/> کمتر یا مساوی باشد برنده است.
        /// </summary>
        public decimal ResolveUnitPrice(decimal quantity)
        {
            if (PriceTiers is null || PriceTiers.Count == 0)
                return Price;

            var matched = PriceTiers
                .Where(t => t.MinQuantity > 0m && quantity >= t.MinQuantity)
                .OrderByDescending(t => t.MinQuantity)
                .FirstOrDefault();

            return matched?.UnitPrice ?? Price;
        }

        [Timestamp]
        public byte[] RowVersion { get; set; } = new byte[8];
    }

    public enum SellerProductStatus
    {
        Draft = 0,
        Active = 1,
        Inactive = 2
    }
}