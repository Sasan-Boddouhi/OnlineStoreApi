using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities
{
    /// <summary>
    /// Batch 51 (FIN-07): سرِ یک سند دفتر مالی. هر سند چند خط بدهکار/بستانکار دارد و جمع آن‌ها برابر است.
    /// دفتر فقط الحاقی است: <c>AppDbContext</c> هر به‌روزرسانی یا حذف این دو موجودیت را رد می‌کند.
    /// مبلغ‌ها ریال کامل (عدد صحیح) هستند.
    /// </summary>
    [Table("LedgerTransaction")]
    public class LedgerTransaction
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int LedgerTransactionId { get; set; }

        /// <summary>نوع رویداد: PaymentCaptured، SellerGroupDelivered، RefundRequested، RefundConfirmed، PayoutPaid، SellerDebtCreated.</summary>
        [Required]
        [MaxLength(50)]
        public string Kind { get; set; } = null!;

        public DateTime OccurredAtUtc { get; set; }

        public int? OrderId { get; set; }
        public int? PaymentId { get; set; }
        public int? SellerPayoutId { get; set; }
        public int? SellerDebtId { get; set; }
        public int? OrderSellerGroupId { get; set; }
        public int? SellerId { get; set; }

        /// <summary>Phase 17 (Batch 114): شناسهٔ درخواست مرجوعی برای جلوگیری از ردشدن مرجوعی‌های دوم و بعدی روی یک سفارش.</summary>
        public int? ReturnRequestId { get; set; }

        [MaxLength(500)]
        public string? Description { get; set; }

        public virtual ICollection<LedgerLine> Lines { get; set; } = new List<LedgerLine>();
    }

    /// <summary>Batch 51: یک خط سند دفتر. دقیقاً یکی از <see cref="Debit"/>/<see cref="Credit"/> مثبت است.</summary>
    [Table("LedgerLine")]
    public class LedgerLine
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int LedgerLineId { get; set; }

        public int LedgerTransactionId { get; set; }

        [ForeignKey(nameof(LedgerTransactionId))]
        public virtual LedgerTransaction Transaction { get; set; } = null!;

        /// <summary>کد حساب: GatewayClearing، Bank، SellerPayable، SellerPayableAvailable، PlatformCommission، PlatformCouponExpense، SellerDebtReceivable، CustomerRefundPayable.</summary>
        [Required]
        [MaxLength(50)]
        public string Account { get; set; } = null!;

        /// <summary>فروشندهٔ مربوط به این خط (برای حساب‌های فروشنده).</summary>
        public int? SellerId { get; set; }

        /// <summary>برای فیلترهای گزارش؛ از سرِ سند کپی می‌شود.</summary>
        public int? OrderId { get; set; }

        public DateTime OccurredAtUtc { get; set; }

        [Column(TypeName = "decimal(18,0)")]
        public decimal Debit { get; set; }

        [Column(TypeName = "decimal(18,0)")]
        public decimal Credit { get; set; }
    }

    /// <summary>Batch 51: کدهای ثابت حساب‌های دفتر.</summary>
    public static class LedgerAccounts
    {
        public const string GatewayClearing = "GatewayClearing";
        public const string Bank = "Bank";
        public const string SellerPayable = "SellerPayable";
        public const string SellerPayableAvailable = "SellerPayableAvailable";
        public const string PlatformCommission = "PlatformCommission";
        public const string PlatformCouponExpense = "PlatformCouponExpense";
        public const string SellerDebtReceivable = "SellerDebtReceivable";
        public const string CustomerRefundPayable = "CustomerRefundPayable";
        /// <summary>Phase 17 (Batch 107): تعهد اعتبار کیف پول مشتریان (بدهکار هنگام مصرف در سفارش، بستانکار هنگام برگشت وجه به کیف پول).</summary>
        public const string CustomerWallet = "CustomerWallet";

        /// <summary>برای ماندهٔ نگاشت‌نشده (مثلاً پرداخت/دادهٔ پیش از Batch 51 که بستهٔ فروشنده ندارد).</summary>
        public const string Unallocated = "Unallocated";
    }

    /// <summary>Batch 51: انواع سند دفتر؛ برای شناسه‌ی یکتای هر رویداد (همراه با شناسهٔ منبع).</summary>
    public static class LedgerKinds
    {
        public const string PaymentCaptured = "PaymentCaptured";
        public const string SellerGroupDelivered = "SellerGroupDelivered";
        public const string RefundRequested = "RefundRequested";
        public const string RefundConfirmed = "RefundConfirmed";
        public const string PayoutPaid = "PayoutPaid";
        public const string SellerDebtCreated = "SellerDebtCreated";

        /// <summary>Phase 17 (Batch 117): لغو/بخشش بدهی بازپس‌گیری هنگام لغو تسویهٔ پرداخت‌نشدهٔ فروشنده.</summary>
        public const string SellerDebtCancelled = "SellerDebtCancelled";

        /// <summary>Batch 64: درخواست برگشت وجه مرجوعی جزئی/بسته‌ای.</summary>
        public const string ReturnRefundRequested = "ReturnRefundRequested";

        /// <summary>Batch 64: تأیید برگشت واقعی وجه مرجوعی از بانک.</summary>
        public const string ReturnRefundConfirmed = "ReturnRefundConfirmed";

        /// <summary>Phase 17 (Batch 107): تسویهٔ کامل سفارش از اعتبار کیف پول مشتری.</summary>
        public const string WalletOrderPaid = "WalletOrderPaid";

        /// <summary>Phase 17 (Batch 107): بازگشت وجه سفارش تسویه‌شده با کیف پول.</summary>
        public const string WalletOrderRefunded = "WalletOrderRefunded";

        /// <summary>Phase 17 (Batch 108): تأیید واریز کارت‌به‌کارت / بانکی سفارش توسط ادمین.</summary>
        public const string BankTransferConfirmed = "BankTransferConfirmed";

        /// <summary>Phase 17 (Batch 110): معکوس‌سازی سند واریز کارت‌به‌کارت هنگام لغو یا مرجوعی سفارش.</summary>
        public const string BankTransferRefunded = "BankTransferRefunded";

        /// <summary>Phase 17 (Batch 110): وصول وجه سفارش پرداخت در محل (COD) هنگام تحویل کامل.</summary>
        public const string CodCollected = "CodCollected";

        /// <summary>Phase 17 (Batch 110): معکوس‌سازی سند سفارش COD وصول‌شده هنگام مرجوعی.</summary>
        public const string CodRefunded = "CodRefunded";
    }
}