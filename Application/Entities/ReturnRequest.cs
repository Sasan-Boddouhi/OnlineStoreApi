using Application.Exceptions;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities
{
    /// <summary>
    /// Batch 64 — درخواست مرجوعی مشتری برای <b>یک بستهٔ تحویل‌شده</b> (parcel-level).
    ///
    /// <para>
    /// هر درخواست فقط به یک <see cref="OrderSellerGroup"/> تعلق دارد: مشتری اقلام یک بسته را انتخاب می‌کند و
    /// فروشندهٔ همان بسته (یا ادمین) تصمیم می‌گیرد. این کار «تصمیم فروشنده» را بدون نیاز به هماهنگی چند فروشنده
    /// ممکن می‌کند و reversal را در سطح همان بسته نگه می‌دارد.
    /// </para>
    /// <para>
    /// چرخهٔ عمر: <c>Requested</c> → <c>Approved</c> | <c>Rejected</c>. تأیید، مرجوعی اقلام و بازگشت موجودی
    /// (فقط کالای قابل‌فروش) را انجام می‌دهد و مبلغ برگشت را ثبت می‌کند؛ پرداخت واقعی در بانک با
    /// <see cref="ConfirmRefund"/> تأیید می‌شود. هیچ‌گاه میان‌بری به «برگشت‌داده‌شده» بدون تأیید بانکی وجود ندارد.
    /// </para>
    /// </summary>
    [Table("ReturnRequest")]
    public class ReturnRequest : AuditableEntity
    {
        [Key]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        public int ReturnRequestId { get; private set; }

        /// <summary>شمارهٔ خوانا و یکتا؛ پس از درج از شناسه ساخته می‌شود (<c>RR00000001</c>).</summary>
        [Required, MaxLength(20)]
        public string ReturnNumber { get; set; } = "T" + Guid.NewGuid().ToString("N")[..12];

        public int OrderId { get; private set; }

        [ForeignKey(nameof(OrderId))]
        public virtual Order Order { get; private set; } = null!;

        public int CustomerId { get; private set; }

        [ForeignKey(nameof(CustomerId))]
        public virtual Customer Customer { get; private set; } = null!;

        /// <summary>بسته‌ای که اقلام این درخواست به آن تعلق دارند.</summary>
        public int OrderSellerGroupId { get; private set; }

        [ForeignKey(nameof(OrderSellerGroupId))]
        public virtual OrderSellerGroup OrderSellerGroup { get; private set; } = null!;

        [Required]
        public ReturnRequestStatus Status { get; private set; } = ReturnRequestStatus.Requested;

        /// <summary>دلیل مشتری (متن آزاد).</summary>
        [Required, MaxLength(1000)]
        public string Reason { get; private set; } = null!;

        public DateTime RequestedAtUtc { get; private set; }

        public DateTime? DecidedAtUtc { get; private set; }

        public int? DecidedByUserId { get; private set; }

        [MaxLength(1000)]
        public string? DecisionNote { get; private set; }

        /// <summary>مبلغی که باید به مشتری برگردد؛ هنگام تأیید نهایی می‌شود.</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal RefundAmount { get; private set; }

        /// <summary>سهم فروشنده از اقلام مرجوع‌شده که به‌صورت بدهی از تسویه‌های او کسر می‌شود.</summary>
        [Column(TypeName = "decimal(18,2)")]
        public decimal SellerClawbackAmount { get; private set; }

        public DateTime? RefundRequestedAtUtc { get; private set; }

        public DateTime? RefundedAtUtc { get; private set; }

        /// <summary>شمارهٔ پیگیری بانکیِ برگشت وجه.</summary>
        [MaxLength(100)]
        public string? RefundReference { get; private set; }

        [Timestamp]
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();

        public virtual ICollection<ReturnRequestItem> Items { get; private set; } = new HashSet<ReturnRequestItem>();

        private ReturnRequest() { }

        public ReturnRequest(Order order, int customerId, OrderSellerGroup group, string reason, DateTime nowUtc)
        {
            ArgumentNullException.ThrowIfNull(order);
            ArgumentNullException.ThrowIfNull(group);

            Order = order;
            OrderId = order.OrderId;
            CustomerId = customerId;
            OrderSellerGroup = group;
            OrderSellerGroupId = group.OrderSellerGroupId;
            Reason = string.IsNullOrWhiteSpace(reason) ? "return requested" : Truncate(reason.Trim(), 1000);
            RequestedAtUtc = nowUtc;
            CreatedOn = nowUtc;
            ModifiedOn = nowUtc;
        }

        /// <summary>تأیید درخواست؛ فقط از <see cref="ReturnRequestStatus.Requested"/>.</summary>
        public void Approve(int decidedByUserId, string? note, DateTime nowUtc)
        {
            EnsureRequested();
            Status = ReturnRequestStatus.Approved;
            DecidedAtUtc = nowUtc;
            DecidedByUserId = decidedByUserId;
            DecisionNote = string.IsNullOrWhiteSpace(note) ? null : Truncate(note.Trim(), 1000);
            ModifiedOn = nowUtc;
        }

        /// <summary>رد درخواست؛ فقط از <see cref="ReturnRequestStatus.Requested"/>.</summary>
        public void Reject(int decidedByUserId, string note, DateTime nowUtc)
        {
            EnsureRequested();
            Status = ReturnRequestStatus.Rejected;
            DecidedAtUtc = nowUtc;
            DecidedByUserId = decidedByUserId;
            DecisionNote = string.IsNullOrWhiteSpace(note) ? null : Truncate(note.Trim(), 1000);
            ModifiedOn = nowUtc;
        }

        /// <summary>ثبت مبلغ نهایی برگشت و سهم بازپس‌گیری فروشنده هنگام تأیید.</summary>
        public void RecordRefund(decimal refundAmount, decimal sellerClawbackAmount, DateTime nowUtc)
        {
            if (Status != ReturnRequestStatus.Approved)
                throw new BusinessRuleViolationException("Only an approved request can record a refund.", "RETURN_INVALID_STATE");

            if (refundAmount < 0 || sellerClawbackAmount < 0)
                throw new ArgumentOutOfRangeException(nameof(refundAmount), "Return amounts cannot be negative.");

            RefundAmount = refundAmount;
            SellerClawbackAmount = sellerClawbackAmount;
            RefundRequestedAtUtc = refundAmount > 0 ? nowUtc : null;
            ModifiedOn = nowUtc;
        }

        /// <summary>تأیید برگشت واقعی پول در بانک؛ فقط برای درخواست تأییدشدهٔ دارای مبلغ برگشت.</summary>
        public void ConfirmRefund(string bankReference, DateTime nowUtc, DateTime? refundedAtUtc = null)
        {
            if (Status != ReturnRequestStatus.Approved || RefundRequestedAtUtc is null)
                throw new BusinessRuleViolationException("This return request has no pending refund.", "RETURN_REFUND_NOT_PENDING");

            if (RefundedAtUtc is not null)
                throw new BusinessRuleViolationException("This refund is already confirmed.", "RETURN_REFUND_ALREADY_CONFIRMED");

            if (string.IsNullOrWhiteSpace(bankReference))
                throw new UnprocessableEntityException("شمارهٔ پیگیری بانکی برگشت وجه الزامی است.", "VALIDATION_ERROR");

            RefundedAtUtc = refundedAtUtc ?? nowUtc;
            RefundReference = Truncate(bankReference.Trim(), 100);
            ModifiedOn = nowUtc;
        }

        private void EnsureRequested()
        {
            if (Status != ReturnRequestStatus.Requested)
                throw new ConflictException("این درخواست مرجوعی قبلاً بررسی شده است.", "RETURN_ALREADY_DECIDED");
        }

        private static string Truncate(string value, int maxLength)
            => value.Length <= maxLength ? value : value[..maxLength];
    }

    /// <summary>Batch 64 — وضعیت درخواست مرجوعی.</summary>
    public enum ReturnRequestStatus
    {
        Requested = 0,
        Approved = 1,
        Rejected = 2
    }
}