using Application.Exceptions;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities
{
    /// <summary>
    /// Batch 64 — یک قلم از درخواست مرجوعی. مقدار و مبالغ هنگام ثبت درخواست snapshot می‌شوند تا تصمیم
    /// بعدی به قیمت یا تخفیف فعلی وابسته نباشد.
    /// </summary>
    [Table("ReturnRequestItem")]
    public class ReturnRequestItem : AuditableEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int ReturnRequestItemId { get; private set; }

        public int ReturnRequestId { get; private set; }

        [ForeignKey(nameof(ReturnRequestId))]
        public virtual ReturnRequest ReturnRequest { get; private set; } = null!;

        public int OrderItemId { get; private set; }

        [ForeignKey(nameof(OrderItemId))]
        public virtual OrderItem OrderItem { get; private set; } = null!;

        /// <summary>مقدار مرجوعی این قلم (می‌تواند کمتر از مقدار سفارش باشد).</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal Quantity { get; private set; }

        /// <summary>سهم مشتری از این مقدار (پس از سهم تخفیف)؛ ریال کامل.</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal RefundAmount { get; private set; }

        /// <summary>سهم فروشنده از این مقدار که باید از تسویه‌های او کسر شود؛ ریال کامل.</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal SellerClawbackAmount { get; private set; }

        /// <summary>تصمیم بررسی‌کننده: آیا کالا قابل‌فروش است و باید به موجودی برگردد؟</summary>
        public bool Restock { get; private set; }

        /// <summary>نتیجهٔ واقعی بازگشت به موجودی (اگر Listing دیگر قابل‌فروش نبود، false می‌ماند).</summary>
        public bool Restocked { get; private set; }

        private ReturnRequestItem() { }

        public ReturnRequestItem(int orderItemId, decimal quantity, decimal refundAmount, decimal sellerClawbackAmount, DateTime createdAtUtc)
        {
            if (quantity <= 0)
                throw new ArgumentOutOfRangeException(nameof(quantity), "Return quantity must be positive.");
            if (refundAmount < 0 || sellerClawbackAmount < 0)
                throw new ArgumentOutOfRangeException(nameof(refundAmount), "Return amounts cannot be negative.");

            OrderItemId = orderItemId;
            Quantity = quantity;
            RefundAmount = refundAmount;
            SellerClawbackAmount = sellerClawbackAmount;

            CreatedOn = createdAtUtc;
            ModifiedOn = createdAtUtc;
        }

        /// <summary>ثبت تصمیم بازگشت به موجودی برای این قلم.</summary>
        public void Decide(bool restock) => Restock = restock;

        /// <summary>نتیجهٔ بازگشت به موجودی را ثبت می‌کند.</summary>
        public void MarkRestocked(bool restocked) => Restocked = restocked;
    }
}