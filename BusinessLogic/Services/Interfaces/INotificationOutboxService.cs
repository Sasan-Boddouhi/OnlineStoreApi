using Application.Entities;

namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// Batch 92 (FP 38) — درج پیام‌های اعلان در <see cref="OutboxMessage"/> داخل همان تراکنش رویداد دامنه
/// (بدون فراخوانی <c>SaveChangesAsync</c> تا همراه با تغییر اصلی commit یا rollback شود).
/// </summary>
public interface INotificationOutboxService
{
    Task EnqueueOrderPaidAsync(Order order, decimal paidAmount, CancellationToken cancellationToken = default);

    Task EnqueueOrderShippedAsync(Order order, OrderSellerGroup group, CancellationToken cancellationToken = default);

    Task EnqueuePaymentRefundConfirmedAsync(Payment payment, CancellationToken cancellationToken = default);

    Task EnqueueReturnRefundConfirmedAsync(ReturnRequest returnRequest, CancellationToken cancellationToken = default);

    Task EnqueuePayoutPaidAsync(SellerPayout payout, Seller seller, CancellationToken cancellationToken = default);

    /// <summary>Phase 16 (Batch 98): درج پیامک «موجود شد خبرم کن» برای مشترکان منتظر یک واریانت (داخل همان SaveChanges).</summary>
    Task EnqueueStockAvailableForVariantAsync(int variantId, CancellationToken cancellationToken = default);
}