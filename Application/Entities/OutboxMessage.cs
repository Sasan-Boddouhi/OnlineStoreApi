using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>
/// Batch 92 (FP 38) — پیام خروجی اعلان (Transactional Outbox).
/// در همان تراکنش رویداد تجاری (پرداخت، ارسال، تأیید برگشت وجه، پرداخت تسویه) درج می‌شود
/// و توسط سرویس پس‌زمینه با قفل انحصاری (<c>sp_getapplock</c>) از راه <c>ISmsSender</c> ارسال می‌گردد.
/// </summary>
[Table("OutboxMessage")]
public class OutboxMessage
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long OutboxMessageId { get; set; }

    [Required, MaxLength(80)]
    public string EventType { get; set; } = null!;

    /// <summary>شماره موبایل استاندارد گیرنده (<c>09xxxxxxxxx</c>).</summary>
    [Required, MaxLength(20)]
    public string RecipientPhone { get; set; } = null!;

    [Required, MaxLength(2000)]
    public string PayloadJson { get; set; } = null!;

    /// <summary>کلید یکتا برای جلوگیری از درج تکراری همان اعلان در تکرارهای idempotent.</summary>
    [Required, MaxLength(120)]
    public string DeduplicationKey { get; set; } = null!;

    public OutboxMessageStatus Status { get; private set; } = OutboxMessageStatus.Pending;

    public int AttemptCount { get; private set; }

    public DateTime CreatedAtUtc { get; set; }

    public DateTime NextAttemptAtUtc { get; set; }

    public DateTime? ProcessedAtUtc { get; private set; }

    [MaxLength(500)]
    public string? LastError { get; private set; }

    public void MarkSent(DateTime sentAtUtc)
    {
        Status = OutboxMessageStatus.Sent;
        AttemptCount++;
        ProcessedAtUtc = sentAtUtc;
        LastError = null;
    }

    public void RecordFailure(string? error, DateTime nowUtc, int maxAttempts)
    {
        AttemptCount++;
        var trimmed = string.IsNullOrWhiteSpace(error) ? "SMS dispatch failed." : error.Trim();
        LastError = trimmed.Length > 500 ? trimmed[..500] : trimmed;

        if (AttemptCount >= Math.Max(1, maxAttempts))
        {
            Status = OutboxMessageStatus.Failed;
            ProcessedAtUtc = nowUtc;
        }
        else
        {
            // عقب‌نشینی نمایی (۱، ۲، ۴، ۸، … دقیقه؛ سقف ۳۰ دقیقه)
            var delayMinutes = Math.Min(30, 1 << Math.Min(AttemptCount - 1, 5));
            NextAttemptAtUtc = nowUtc.AddMinutes(delayMinutes);
        }
    }

    /// <summary>Phase 17 (Batch 104): بازگرداندن پیام ناموفق به صف ارسال برای تلاش مجدد دستی توسط ادمین.</summary>
    public void RequeueForRetry(DateTime nowUtc)
    {
        Status = OutboxMessageStatus.Pending;
        AttemptCount = 0;
        NextAttemptAtUtc = nowUtc;
        ProcessedAtUtc = null;
        LastError = null;
    }
}

public enum OutboxMessageStatus
{
    Pending = 0,
    Sent = 1,
    Failed = 2
}

public static class OutboxEventTypes
{
    public const string OrderPaid = "Order.Paid";
    public const string OrderShipped = "Order.Shipped";
    public const string RefundConfirmed = "Refund.Confirmed";
    public const string PayoutPaid = "Payout.Paid";
    public const string StockAvailable = "Stock.Available";
}