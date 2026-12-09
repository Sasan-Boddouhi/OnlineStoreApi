using Application.Common.Helpers;
using Application.Exceptions;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities
{
    [Table("OrderItem")]
    public class OrderItem : AuditableEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int OrderItemId { get; set; }

        public int OrderId { get; set; }
        public virtual Order Order { get; set; } = null!;

        public int ProductId { get; set; }
        [ForeignKey(nameof(ProductId))]
        public virtual Product Product { get; set; } = null!;

        /// <summary>
        /// Phase 2 (D5): هر آیتم سفارش می‌داند کدام پیشنهاد فروش را خریده است.
        /// در فاز ۲ nullable است (dual-write tolerance) و در فاز ۳ الزامی می‌شود.
        /// </summary>
        public int ListingId { get; set; }

        [ForeignKey(nameof(ListingId))]
        public virtual SellerProduct Listing { get; set; } = null!;

        /// <summary>
        /// Phase 6: snapshot واریانتِ خریداری‌شده.
        /// مرجع تراکنشی همچنان ListingId است؛ این ستون فقط برای تاریخ‌نگاری دقیق است
        /// تا اگر بعداً Listing به واریانت دیگری منتقل شد، سابقهٔ سفارش تحریف نشود.
        /// </summary>
        public int? VariantId { get; set; }

        [ForeignKey(nameof(VariantId))]
        public virtual ProductVariant? Variant { get; set; }

        /// <summary>
        /// Phase 3: آیتم به گروه فروشندهٔ خود تعلق دارد.
        /// در فاز ۳ از nullable به required ارتقا می‌یابد (گام ۳ بخش ۵.۴).
        /// </summary>
        public int? OrderSellerGroupId { get; set; }

        [ForeignKey(nameof(OrderSellerGroupId))]
        public virtual OrderSellerGroup? OrderSellerGroup { get; set; }

        [Required]
        [Column(TypeName = "decimal(18,2)")]
        public decimal Quantity { get; set; }

        [Required]
        [Column(TypeName = "decimal(18,2)")]
        public decimal UnitPrice { get; set; }

        /// <summary>مقدار × قیمت واحد، گردشده به ریال کامل (Batch 45b، <see cref="RialMoney.LineTotal"/>).</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalPrice { get; private set; }

        [MaxLength(200)]
        public string? ProductName { get; set; }

        [MaxLength(200)]
        public string? VariantName { get; set; }

        [MaxLength(500)]
        public string? ProductImageUrl { get; set; }

        [MaxLength(150)]
        public string? SellerStoreName { get; set; }

        [MaxLength(200)]
        public string? Description { get; set; }

        /// <summary>
        /// Batch 64: مقدار مرجوع‌شدهٔ این قلم (تجمعی). مقدار مرجوعی هر درخواست از مقدار سفارش کم می‌شود و
        /// هیچ قلمی بیش از مقدار خریداری‌شده مرجوع نمی‌شود.
        /// </summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal ReturnedQuantity { get; private set; }

        /// <summary>مقداری که هنوز قابل مرجوع‌شدن است.</summary>
        [NotMapped]
        public decimal RemainingReturnableQuantity => Quantity - ReturnedQuantity;

        public virtual ProductReview? Review { get; set; }

        // سازنده بدون پارامتر برای EF Core (private یا protected)
        private OrderItem() { }

        // سازنده برای ایجاد OrderItem با محاسبه TotalPrice
        public OrderItem(int productId, decimal quantity, decimal unitPrice, string? description = null)
        {
            ProductId = productId;
            Quantity = quantity;
            UnitPrice = unitPrice;
            Description = description;
            TotalPrice = RialMoney.LineTotal(quantity, unitPrice);
        }

        // متد به‌روزرسانی مقدار (در صورت نیاز)
        public void UpdateQuantity(decimal newQuantity)
        {
            if (newQuantity <= 0) throw new ArgumentException("Quantity must be positive.");
            Quantity = newQuantity;
            TotalPrice = RialMoney.LineTotal(Quantity, UnitPrice);
        }

        /// <summary>
        /// Batch 64: ثبت مرجوعی یک مقدار از این قلم. مقدار باید مثبت و از باقی‌ماندهٔ قابل مرجوع بیشتر نباشد؛
        /// بنابراین دو درخواست هم‌زمان نمی‌توانند بیش از مقدار خریداری‌شده مرجوع کنند.
        /// </summary>
        public void RegisterReturn(decimal quantity)
        {
            if (quantity <= 0)
                throw new BusinessRuleViolationException(
                    "مقدار مرجوعی باید بزرگ‌تر از صفر باشد.", "RETURN_QUANTITY_INVALID");

            if (ReturnedQuantity + quantity > Quantity)
                throw new BusinessRuleViolationException(
                    "مقدار مرجوعی از مقدار خریداری‌شدهٔ این قلم بیشتر است.", "RETURN_QUANTITY_EXCEEDED");

            ReturnedQuantity += quantity;
        }
    }
}