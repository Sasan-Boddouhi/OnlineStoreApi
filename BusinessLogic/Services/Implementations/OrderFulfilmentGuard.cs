using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 4 (F-02) — قواعد مشترک ارسال و تحویل گروه فروشنده.
///
/// <para>
/// تعریف «سفارش پرداخت‌شده» (تنها منبع حقیقت):
/// سفارش در یکی از وضعیت‌های Processing/Shipped/Delivered است
/// <b>و</b> دست‌کم یک <see cref="Payment"/> با وضعیت <see cref="PaymentState.Succeeded"/> دارد.
/// </para>
/// <para>
/// وضعیت سفارش به‌تنهایی کافی نیست: تأیید ادمین (<c>ConfirmOrderAsync</c>) سفارش را
/// بی‌پرداخت به Processing می‌برد. پرداخت موفق به‌تنهایی هم کافی نیست: اگر همگام‌سازی سفارش پس از برداشت
/// شکسته باشد سفارش Pending می‌ماند، و برگشت وجه پرداخت را RefundPending/Refunded می‌کند (Batch 41).
/// </para>
/// <para>
/// همهٔ رد شدن‌ها <see cref="ConflictException"/> (409) هستند تا هیچ
/// InvalidOperationException دامنه‌ای به 500 تبدیل نشود.
/// </para>
/// </summary>
internal static class OrderFulfilmentGuard
{
    /// <summary>
    /// ارسال یا تحویل را برای سفارشی که پرداخت‌شده نیست، یا لغو/مرجوع/برگشت وجه شده، رد می‌کند.
    /// </summary>
    public static async Task EnsureOrderIsPaidAsync(
        IUnitOfWork unitOfWork,
        Order order,
        CancellationToken cancellationToken)
    {
        if (order.Status == OrderStatus.Cancelled)
            throw new ConflictException("این سفارش لغو شده است و قابل ارسال یا تحویل نیست.", "ORDER_CANCELLED");

        if (order.Status == OrderStatus.Returned)
            throw new ConflictException("این سفارش مرجوع شده است و قابل ارسال یا تحویل نیست.", "ORDER_RETURNED");

        var paymentStates = await unitOfWork.Repository<Payment>()
            .Query()
            .Where(p => p.OrderId == order.OrderId)
            .Select(p => p.State)
            .ToListAsync(cancellationToken);

        var paidByWallet = order.PaidAtUtc.HasValue && order.WalletAmountUsed >= order.TotalAmount && order.TotalAmount > 0m;
        var paidByBankTransfer = order.PaidAtUtc.HasValue && order.PaymentMethod == OrderPaymentMethod.BankTransfer;
        var isCashOnDelivery = order.PaymentMethod == OrderPaymentMethod.CashOnDelivery;

        if (!paymentStates.Contains(PaymentState.Succeeded) && !paidByWallet && !paidByBankTransfer && !isCashOnDelivery)
        {
            // Batch 41: برگشت وجهِ ثبت‌شده (Refunded) و برگشت وجهِ در انتظار (RefundPending) هر دو یعنی پول این سفارش برمی‌گردد.
            if (paymentStates.Contains(PaymentState.Refunded) || paymentStates.Contains(PaymentState.RefundPending))
                throw new ConflictException("وجه این سفارش به مشتری برگشت داده شده یا در انتظار برگشت است و قابل ارسال یا تحویل نیست.", "ORDER_REFUNDED");

            throw new ConflictException("این سفارش هنوز پرداخت نشده است و قابل ارسال یا تحویل نیست.", "ORDER_NOT_PAID");
        }

        // پرداخت موفق دارد ولی هنوز به چرخهٔ پردازش وارد نشده (همگام‌سازی سفارش پس از برداشت شکسته است).
        if (order.Status == OrderStatus.Pending)
            throw new ConflictException("این سفارش هنوز پرداخت و تأیید نهایی نشده است و قابل ارسال یا تحویل نیست.", "ORDER_NOT_PAID");
    }

    /// <summary>ارسال فقط از Processing (آینهٔ گارد <see cref="OrderSellerGroup.MarkShipped"/>).</summary>
    public static void EnsureGroupCanBeShipped(OrderSellerGroup group)
    {
        if (group.Status != SellerGroupStatus.Processing)
            throw new ConflictException(
                $"فقط بستهٔ در حال پردازش قابل ارسال است؛ وضعیت فعلی بسته: {group.Status}.",
                "GROUP_NOT_PROCESSING");
    }

    /// <summary>تحویل فقط از Shipped (آینهٔ گارد <see cref="OrderSellerGroup.MarkDelivered"/>).</summary>
    public static void EnsureGroupCanBeDelivered(OrderSellerGroup group)
    {
        if (group.Status != SellerGroupStatus.Shipped)
            throw new ConflictException(
                $"این بسته هنوز ارسال نشده است و قابل تحویل نیست؛ وضعیت فعلی بسته: {group.Status}.",
                "GROUP_NOT_SHIPPED");
    }

    /// <summary>
    /// برای گروه تحویل‌شده، اگر تسویه‌ای ندارد، یک SellerPayout می‌سازد (یک تسویه به‌ازای هر گروه).
    /// فراخواننده باید پیش‌تر <see cref="EnsureOrderIsPaidAsync"/> را گذرانده باشد.
    /// ایندکس یکتای SellerPayout.OrderSellerGroupId آخرین سد در برابر درخواست‌های هم‌زمان است.
    /// Batch 44 (FIN-02): تسویه از <c>DeliveredAt + holdDays</c> قابل پرداخت است (پنجرهٔ مرجوعی، PayoutSettings:HoldDays).
    /// </summary>
    /// <returns><c>true</c> اگر تسویهٔ تازه‌ای اضافه شد.</returns>
    public static async Task<bool> AddPayoutIfMissingAsync(
        IUnitOfWork unitOfWork,
        OrderSellerGroup group,
        DateTime periodStart,
        DateTime now,
        int holdDays,
        CancellationToken cancellationToken)
    {
        if (group.Status != SellerGroupStatus.Delivered)
            throw new BusinessRuleViolationException("A payout can only be created for a delivered group.", "GROUP_INVALID_STATE");

        // Phase 17 (Batch 116): در حالت SingleVendor، فروشندهٔ رسمی فروشگاه به خودش بدهکار نیست؛
        // از ایجاد SellerPayout صوری (که حساب بانکی ندارد و هرگز پرداخت نمی‌شود) جلوگیری می‌کنیم.
        var settingsRepo = unitOfWork.Repository<StoreSettings>();
        if (settingsRepo is not null)
        {
            var storeMode = await settingsRepo.Query().AsNoTracking()
                .Where(s => s.Id == StoreSettings.SingletonId)
                .Select(s => (StoreMode?)s.StoreMode)
                .FirstOrDefaultAsync(cancellationToken);

            if (storeMode == StoreMode.SingleVendor)
            {
                var sellerRepo = unitOfWork.Repository<Seller>();
                var isStoreDefault = sellerRepo is not null && await sellerRepo.Query().AsNoTracking()
                    .Where(s => s.SellerId == group.SellerId)
                    .Select(s => s.IsStoreDefault)
                    .FirstOrDefaultAsync(cancellationToken);

                if (isStoreDefault)
                    return false;
            }
        }

        var exists = await unitOfWork.Repository<SellerPayout>()
            .AnyAsync(p => p.OrderSellerGroupId == group.OrderSellerGroupId, cancellationToken);

        if (exists)
            return false;

        var payout = new SellerPayout(
            group.SellerId,
            group.OrderSellerGroupId,
            group.SellerPayable,
            periodStart,
            now,
            (group.DeliveredAt ?? now).AddDays(holdDays));

        await unitOfWork.Repository<SellerPayout>().AddAsync(payout, cancellationToken);
        return true;
    }

    /// <summary>
    /// ذخیرهٔ تغییرات ارسال/تحویل. تداخل هم‌زمان (RowVersion گروه/سفارش یا ایندکس یکتای
    /// تسویهٔ همان گروه) به 409 تبدیل می‌شود، نه 500.
    /// </summary>
    /// <param name="unitOfWork">واحد کار جاری.</param>
    /// <param name="payoutGroupIds">گروه‌هایی که در این ذخیره برایشان تسویهٔ تازه اضافه شده است.</param>
    /// <param name="cancellationToken">توکن لغو.</param>
    public static async Task SaveAsync(
        IUnitOfWork unitOfWork,
        IReadOnlyCollection<int> payoutGroupIds,
        CancellationToken cancellationToken)
    {
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("تغییرات هم‌زمان رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }
        catch (DbUpdateException) when (payoutGroupIds.Count > 0)
        {
            // درخواست دیگری هم‌زمان همین گروه را تحویل داده و تسویه‌اش را ساخته است
            // (ایندکس یکتای SellerPayout.OrderSellerGroupId). خطای دیگر دیتابیس پنهان نمی‌شود.
            if (!await PayoutAlreadyExistsAsync(unitOfWork, payoutGroupIds))
                throw;

            throw new ConflictException("این بسته هم‌زمان توسط درخواست دیگری تحویل شد. لطفاً وضعیت را دوباره بررسی کنید.", "CONCURRENCY_CONFLICT");
        }
    }

    private static Task<bool> PayoutAlreadyExistsAsync(IUnitOfWork unitOfWork, IReadOnlyCollection<int> groupIds)
        => unitOfWork.Repository<SellerPayout>()
            .Query()
            .AsNoTracking()
            .AnyAsync(p => p.OrderSellerGroupId != null && groupIds.Contains(p.OrderSellerGroupId.Value));
}