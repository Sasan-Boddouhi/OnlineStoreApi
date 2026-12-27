using Application.Entities;
using BusinessLogic.DTOs.Finance;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Batch 51 (FIN-07): یک خط درخواست ثبت دفتر.</summary>
public sealed record LedgerEntryLine(string Account, decimal Debit, decimal Credit, int? SellerId = null);

/// <summary>
/// Batch 51 (FIN-07): سند دفتری که باید ثبت شود. جمع بدهکار و بستانکار باید برابر باشد و مبلغ‌ها ریال کامل.
/// شناسه‌های منبع برای یکتایی رویداد استفاده می‌شوند: هر (نوع، شناسهٔ منبع) حداکثر یک بار ثبت می‌شود.
/// </summary>
public sealed record LedgerEntry(
    string Kind,
    DateTime OccurredAtUtc,
    IReadOnlyList<LedgerEntryLine> Lines,
    int? OrderId = null,
    int? PaymentId = null,
    int? SellerPayoutId = null,
    int? SellerDebtId = null,
    int? OrderSellerGroupId = null,
    int? SellerId = null,
    string? Description = null,
    int? ReturnRequestId = null);

/// <summary>
/// Batch 51 (FIN-07) — دفتر مالی حداقلی (دو طرفه، فقط الحاقی).
/// <para>
/// فراخوانی‌ها موجودیت را به واحد کار اضافه می‌کنند و <b>SaveChanges نمی‌زنند</b>؛ هر ثبت در همان تراکنش
/// عملیات تجاری ذخیره می‌شود. سند نامتوازن یا با مبلغ کسری ریال با <see cref="InvalidOperationException"/> رد می‌شود.
/// </para>
/// </summary>
public interface ILedgerService
{
    /// <summary>ثبت یک سند خام؛ نامتوازن ⇒ استثنا. اگر همان رویداد قبلاً ثبت شده باشد null برمی‌گرداند.</summary>
    Task<LedgerTransaction?> PostAsync(LedgerEntry entry, CancellationToken cancellationToken = default);

    /// <summary>
    /// پرداخت برداشت‌شده: بدهکار GatewayClearing؛ بستانکار سهم هر فروشنده، کمیسیون پلتفرم؛ بدهکار هزینهٔ کوپن پلتفرم.
    /// </summary>
    Task PostPaymentCapturedAsync(Order order, Payment payment, CancellationToken cancellationToken = default);

    /// <summary>تحویل بسته: سهم فروشنده از «قابل پرداخت» به «آمادهٔ تسویه» منتقل می‌شود.</summary>
    Task PostSellerGroupDeliveredAsync(OrderSellerGroup group, CancellationToken cancellationToken = default);

    /// <summary>درخواست برگشت وجه: اثر برداشت بر سهم فروشنده/کمیسیون/کوپن معکوس و بدهی به مشتری شناسایی می‌شود.</summary>
    Task PostRefundRequestedAsync(
        Payment payment,
        Order? order,
        CancellationToken cancellationToken = default,
        decimal? gatewayRefundOverride = null,
        decimal? walletRefundOverride = null);

    /// <summary>تأیید برگشت وجه (پول واقعاً برگشته): بدهی مشتری تسویه و از بانک خارج می‌شود.</summary>
    Task PostRefundConfirmedAsync(Payment payment, CancellationToken cancellationToken = default);

    /// <summary>پرداخت تسویه: «آمادهٔ تسویه» کم می‌شود؛ خالص از بانک و کسر بدهی از مطالبات.</summary>
    Task PostPayoutPaidAsync(SellerPayout payout, CancellationToken cancellationToken = default);

    /// <summary>ثبت بدهی بازپس‌گیری: مطالبه از فروشنده و بازگرداندن همان مبلغ به «آمادهٔ تسویه» او.</summary>
    Task PostSellerDebtCreatedAsync(SellerDebt debt, CancellationToken cancellationToken = default);

    /// <summary>Phase 17 (Batch 117): لغو بدهی بازپس‌گیری وقتی تسویهٔ در انتظار همان بسته لغو می‌شود.</summary>
    Task PostSellerDebtCancelledAsync(SellerDebt debt, decimal waivedAmount, DateTime cancelledAtUtc, CancellationToken cancellationToken = default);

    /// <summary>
    /// Batch 64: برگشت وجه مرجوعی جزئی. سهم فروشنده و کمیسیون/تخفیف پلتفرم به نسبت اقلام مرجوع‌شده
    /// معکوس و بدهی به مشتری شناسایی می‌شود (همان الگوی <see cref="PostRefundRequestedAsync"/>).
    /// </summary>
    Task PostReturnRefundRequestedAsync(
        ReturnRequest request,
        Order order,
        OrderSellerGroup group,
        CancellationToken cancellationToken = default,
        bool refundedToWallet = false);

    /// <summary>Batch 64: تأیید برگشت واقعی وجه مرجوعی: بدهی مشتری تسویه و از بانک خارج می‌شود.</summary>
    Task PostReturnRefundConfirmedAsync(ReturnRequest request, CancellationToken cancellationToken = default);

    /// <summary>Phase 17 (Batch 107): تسویهٔ کامل سفارش از کیف پول مشتری (بدهکار CustomerWallet؛ بستانکار سهم فروشنده و کمیسیون).</summary>
    Task PostWalletOrderPaidAsync(Order order, DateTime paidAtUtc, CancellationToken cancellationToken = default);

    /// <summary>Phase 17 (Batch 107): معکوس‌کردن سند سفارش تسویه‌شده با کیف پول هنگام لغو یا مرجوعی.</summary>
    Task PostWalletOrderRefundedAsync(Order order, DateTime occurredAtUtc, CancellationToken cancellationToken = default, decimal? walletAmountOverride = null);

    /// <summary>Phase 17 (Batch 108): تأیید واریز کارت‌به‌کارت / بانکی سفارش توسط ادمین.</summary>
    Task PostBankTransferConfirmedAsync(Order order, DateTime paidAtUtc, CancellationToken cancellationToken = default);

    /// <summary>Phase 17 (Batch 110/114/117): معکوس‌سازی سند سفارش کارت‌به‌کارت تأییدشده هنگام لغو یا مرجوعی.</summary>
    Task PostBankTransferRefundedAsync(
        Order order,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken = default,
        decimal? bankAmountOverride = null,
        decimal? walletAmountOverride = null);

    /// <summary>Phase 17 (Batch 110): ثبت وصول وجه سفارش پرداخت در محل (COD) هنگام تحویل کامل.</summary>
    Task PostCodCollectedAsync(Order order, DateTime paidAtUtc, CancellationToken cancellationToken = default);

    /// <summary>Phase 17 (Batch 110/114/117): معکوس‌سازی سند سفارش COD وصول‌شده هنگام مرجوعی.</summary>
    Task PostCodRefundedAsync(
        Order order,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken = default,
        decimal? bankAmountOverride = null,
        decimal? walletAmountOverride = null);

    /// <summary>فهرست صفحه‌بندی‌شدهٔ اسناد دفتر با فیلتر سفارش/فروشنده/حساب/بازهٔ زمانی.</summary>
    Task<PagedResult<LedgerTransactionDto>> GetLedgerAsync(
        int pageNumber,
        int pageSize,
        int? orderId = null,
        int? sellerId = null,
        string? account = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        CancellationToken cancellationToken = default);

    /// <summary>تراز آزمایشی؛ جمع بدهکار و بستانکار باید برابر باشد.</summary>
    Task<TrialBalanceDto> GetTrialBalanceAsync(
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        CancellationToken cancellationToken = default);
}