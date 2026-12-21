using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 41 (FIN-01، FIN-03) — تنها روال «برگرداندن سفارش».
///
/// <para>
/// قواعد (یک بار، برای همهٔ مسیرها):
/// </para>
/// <list type="bullet">
/// <item>سفارش: مسیرهای لغو ⇒ Cancelled؛ مرجوعی ⇒ Returned؛ برگشت وجه ادمین ⇒ تحویل‌شده Returned، پیش از ارسالِ کامل
/// Cancelled، سفارشِ «ارسال‌شده» (همهٔ بسته‌ها در راه) دست نمی‌خورد.</item>
/// <item>بسته (گروه فروشنده): Pending/Processing ⇒ لغو و آزادسازی موجودی؛ Shipped ⇒ لغو <b>بدون</b> آزادسازی موجودی
/// (کالا در راه است، نه در انبار)؛ Delivered ⇒ فقط در مرجوعی/برگشت وجه، Returned و آزادسازی موجودی.</item>
/// <item>تسویه: Pending لغو می‌شود؛ برای Paid یک بدهی بازپس‌گیری (SellerDebt) ساخته می‌شود — فقط برای بسته‌هایی که در
/// همین اجرا تغییر وضعیت داده‌اند، پس اجرای دوباره بدهی دوباره نمی‌سازد.</item>
/// <item>کوپن: فقط وقتی سفارش در همین اجرا Cancelled می‌شود و فقط یک بار (CouponQuotaRefunded).</item>
/// <item>پرداخت: پرداخت‌های باز لغو می‌شوند؛ هر پرداخت موفق به RefundPending می‌رود. هیچ پرداختی اینجا Refunded نمی‌شود.</item>
/// </list>
/// <para>
/// همهٔ بررسی‌ها پیش از هر تغییری انجام می‌شود. ذخیره و تراکنش با فراخوان است. به IOrderService و IPaymentService
/// وابسته نیست تا هر دو بتوانند از آن استفاده کنند (بدون چرخهٔ DI).
/// </para>
/// </summary>
public sealed class OrderReversalService : IOrderReversalService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IInventoryService _inventoryService;
    private readonly IAuditService _auditService;
    private readonly ILedgerService _ledgerService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<OrderReversalService> _logger;
    private readonly IWalletService? _walletService;

    public OrderReversalService(
        IUnitOfWork unitOfWork,
        IInventoryService inventoryService,
        IAuditService auditService,
        ILedgerService ledgerService,
        TimeProvider timeProvider,
        ILogger<OrderReversalService> logger,
        IWalletService? walletService = null)
    {
        _unitOfWork = unitOfWork;
        _inventoryService = inventoryService;
        _auditService = auditService;
        _ledgerService = ledgerService;
        _timeProvider = timeProvider;
        _logger = logger;
        _walletService = walletService;
    }

    /// <summary>آنچه بر سر خودِ سفارش می‌آید.</summary>
    private enum OrderMove
    {
        /// <summary>سفارش لغو می‌شود.</summary>
        Cancel,

        /// <summary>سفارش مرجوع می‌شود.</summary>
        Return,

        /// <summary>سفارش قبلاً لغو/مرجوع شده است؛ فقط پرداخت‌ها هم‌راست می‌شوند.</summary>
        AlreadyReversed,

        /// <summary>همهٔ بسته‌ها در راه‌اند؛ سفارش و بسته‌ها دست نمی‌خورند (فقط برگشت وجه ادمین).</summary>
        LeaveInTransit
    }

    public async Task<OrderReversalResult> ReverseAsync(
        Order order,
        OrderReversalKind kind,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var previousStatus = order.Status;
        var groups = order.SellerGroups.OrderBy(g => g.OrderSellerGroupId).ToList();

        var payments = (await _unitOfWork.Repository<Payment>().ListAsync(
                new Spec<Payment>().Where(p => p.OrderId == order.OrderId).AsTracking(),
                cancellationToken))
            .ToList();

        // ---------------- ۱) بررسی‌ها؛ هنوز هیچ‌چیز تغییر نکرده است ----------------

        // FIN-03 / N8: مشتری فقط تا پیش از ارسال اولین بسته می‌تواند لغو کند؛ پس از آن فقط درخواست مرجوعی.
        if (kind == OrderReversalKind.CustomerCancel
            && groups.Any(g => g.Status is SellerGroupStatus.Shipped or SellerGroupStatus.Delivered or SellerGroupStatus.Returned))
        {
            throw new ConflictException(
                "دست‌کم یکی از بسته‌های این سفارش ارسال شده است و سفارش دیگر قابل لغو نیست؛ پس از دریافت کالا می‌توانید درخواست مرجوعی بدهید.",
                "ORDER_PARTLY_SHIPPED");
        }

        var move = ResolveOrderMove(order, kind);
        var allowReturn = kind is OrderReversalKind.AdminReturn or OrderReversalKind.AdminRefund;

        if (move == OrderMove.Cancel && !allowReturn)
        {
            // همان قاعدهٔ OrderSellerGroup.Cancel: بستهٔ تحویل‌شده یا مرجوعی لغو نمی‌شود (مسیر آن مرجوعی/برگشت وجه است).
            var blocking = groups.FirstOrDefault(g => g.Status is SellerGroupStatus.Delivered or SellerGroupStatus.Returned);
            if (blocking is not null)
                throw new BusinessRuleViolationException($"A {blocking.Status} group cannot be cancelled.", "GROUP_INVALID_STATE");
        }

        // Batch 5 (F-05/F-07): Verify یک پرداخت آغاز شده و نتیجه‌اش نامعلوم است؛ شاید پول برداشته شده باشد.
        // لغو بی‌صدای آن پول را بی‌ردپا می‌کند ⇒ 409.
        if (payments.Any(PaymentLifecycle.IsVerificationUnresolved))
            throw new ConflictException(
                "پرداخت این سفارش در حال تأیید است و هنوز نتیجهٔ قطعی ندارد؛ ابتدا تأیید پرداخت را تکرار کنید.",
                "PAYMENT_VERIFICATION_PENDING");

        // Batch 4c + Batch 107/108/114: سفارش پرداخت‌شده (درگاه/کیف پول/کارت‌به‌کارت تأییدشده)، کارت‌به‌کارت دارای فیش ثبت‌شده یا پرداخت در محل هرگز با مهلت زمانی لغو نمی‌شود.
        var paidByWalletFull = order.PaidAtUtc.HasValue && order.WalletAmountUsed >= order.TotalAmount && order.TotalAmount > 0m;
        var paidByBankTransfer = order.PaidAtUtc.HasValue && order.PaymentMethod == OrderPaymentMethod.BankTransfer;
        var submittedBankTransfer = order.PaymentMethod == OrderPaymentMethod.BankTransfer && order.BankTransferSubmittedAtUtc.HasValue;
        if (kind == OrderReversalKind.AbandonedOrder && (payments.Any(p => p.State == PaymentState.Succeeded) || paidByWalletFull || paidByBankTransfer || submittedBankTransfer || order.PaymentMethod == OrderPaymentMethod.CashOnDelivery))
            throw new ConflictException("این سفارش پرداخت شده، دارای فیش واریز ثبت‌شده یا پرداخت در محل است و با مهلت زمانی لغو نمی‌شود.", "ORDER_ALREADY_PAID");

        // ---------------- ۲) سفارش و بسته‌ها ----------------

        var changedGroups = new List<OrderSellerGroup>();
        var inTransitGroupIds = new List<int>();

        if (move == OrderMove.Cancel)
            order.Cancel(now);
        else if (move == OrderMove.Return)
            order.MarkReturned();

        // Phase 17 (Batch 117): محاسبهٔ واحد مرجوعی‌های غیرکیف‌پولی تأییدشده برای جلوگیری از برگشت وجه بیش از مبلغ سفارش.
        var hasGatewayPayment = payments.Any(p => p.State == PaymentState.Succeeded);
        var returnRepo = _unitOfWork.Repository<ReturnRequest>();
        var priorNonWalletReturns = returnRepo is null
            ? 0m
            : (await returnRepo.ListAsync(
                    new Spec<ReturnRequest>().Where(r => r.OrderId == order.OrderId && r.Status == ReturnRequestStatus.Approved),
                    cancellationToken))
                .Where(r => r.RefundReference is null || !r.RefundReference.StartsWith("WALLET:", StringComparison.Ordinal))
                .Sum(r => r.RefundAmount);

        var remainingWalletRefundForLedger = 0m;
        var walletConsumedByNonWalletReturns = Math.Max(0m, priorNonWalletReturns - order.GatewayPayableAmount);

        if (move is OrderMove.Cancel or OrderMove.Return)
        {
            var historyRepo = _unitOfWork.Repository<OrderStatusHistory>();
            if (historyRepo is not null)
            {
                await historyRepo.AddAsync(new OrderStatusHistory
                {
                    OrderId = order.OrderId,
                    FromStatus = previousStatus,
                    ToStatus = order.Status,
                    Note = reason,
                    ChangedAtUtc = now
                }, cancellationToken);
            }

            // Phase 17 (Batch 105/111/117): بازگشت خودکار اعتبار کیف پول مصرف‌شده با کسر مبالغ قبلاً برگشت‌خورده (چه کیف پول و چه سرریز مرجوعی بانکی).
            if (order.WalletAmountUsed > 0m && !order.WalletRefunded && _walletService is not null)
            {
                var customer = await _unitOfWork.Repository<Customer>().GetByIdAsync(order.CustomerId, cancellationToken);
                if (customer is not null)
                {
                    var alreadyRefunded = await _walletService.GetRefundedAmountForOrderAsync(order.OrderId, cancellationToken);
                    var remainingWalletRefund = Math.Max(0m, order.WalletAmountUsed - alreadyRefunded - walletConsumedByNonWalletReturns);
                    remainingWalletRefundForLedger = remainingWalletRefund;

                    if (remainingWalletRefund > 0m)
                    {
                        var txType = move == OrderMove.Return
                            ? WalletTransactionType.ReturnRefund
                            : WalletTransactionType.OrderCancelRefund;

                        await _walletService.RefundOrderInTransactionAsync(
                            customer.UserId,
                            order.OrderId,
                            remainingWalletRefund,
                            txType,
                            $"بازگشت اعتبار کیف پول بابت {(move == OrderMove.Return ? "مرجوعی" : "لغو")} سفارش {order.OrderNumber}",
                            cancellationToken);

                        // اگر سفارش بدون پرداخت درگاهی و به‌طور کامل از کیف پول تسویه شده بود، فقط باقی‌ماندهٔ دفتر مالی معکوس می‌شود.
                        if (paidByWalletFull && !hasGatewayPayment)
                            await _ledgerService.PostWalletOrderRefundedAsync(order, now, cancellationToken, remainingWalletRefund);
                    }

                    order.WalletRefunded = true;
                }
            }

            // Phase 17 (Batch 110/114/117): معکوس‌سازی سند سفارش‌های کارت‌به‌کارت تأییدشده یا COD وصول‌شده با کسر مبالغ قبلاً مرجوع‌شده.
            if (!hasGatewayPayment && !paidByWalletFull && (paidByBankTransfer || (order.PaymentMethod == OrderPaymentMethod.CashOnDelivery && order.PaidAtUtc.HasValue)))
            {
                var remainingBankRefund = Math.Max(0m, order.GatewayPayableAmount - priorNonWalletReturns);

                if (paidByBankTransfer)
                    await _ledgerService.PostBankTransferRefundedAsync(order, now, cancellationToken, remainingBankRefund, remainingWalletRefundForLedger);
                else
                    await _ledgerService.PostCodRefundedAsync(order, now, cancellationToken, remainingBankRefund, remainingWalletRefundForLedger);
            }
        }

        if (move is OrderMove.Cancel or OrderMove.Return)
        {
            foreach (var group in groups)
            {
                switch (group.Status)
                {
                    case SellerGroupStatus.Pending:
                    case SellerGroupStatus.Processing:
                        group.Cancel();
                        await ReleaseStockAsync(order, group, cancellationToken);
                        changedGroups.Add(group);
                        break;

                    case SellerGroupStatus.Shipped:
                        // کالا در راه است، نه در انبار: موجودی آزاد نمی‌شود (FIN-03). اگر بسته برگشت، فروشنده موجودی را دستی اضافه می‌کند.
                        group.Cancel();
                        inTransitGroupIds.Add(group.OrderSellerGroupId);
                        changedGroups.Add(group);
                        break;

                    case SellerGroupStatus.Delivered:
                        group.MarkReturned();
                        await ReleaseStockAsync(order, group, cancellationToken);
                        changedGroups.Add(group);
                        break;

                        // Cancelled / Returned: پایانی؛ کاری نیست.
                }
            }

            // آیتم بدون گروه (دادهٔ پیش از فاز ۳) هرگز ارسال نشده است.
            foreach (var item in order.OrderItems.Where(i => i.OrderSellerGroupId is null && i.OrderSellerGroup is null))
                await ReleaseRemainingStockAsync(item, cancellationToken);
        }

        // ---------------- ۳) تسویه‌ها و بدهی‌های بازپس‌گیری ----------------

        // سفارشِ در راه دست نمی‌خورد، اما پولش برمی‌گردد: فروشنده نباید بابت آن تسویه بگیرد.
        var payoutGroups = move == OrderMove.LeaveInTransit ? groups : changedGroups;
        var (cancelledPayouts, clawbackDebts) = await ReversePayoutsAsync(order, payoutGroups, move, now, cancellationToken);

        // ---------------- ۴) سهمیهٔ کوپن ----------------

        if (move == OrderMove.Cancel)
            await RestoreCouponQuotaAsync(order, cancellationToken);

        // ---------------- ۵) پرداخت‌ها و رسید ----------------

        var cancelledOpenPayments = 0;
        if (move != OrderMove.LeaveInTransit)
        {
            cancelledOpenPayments = await PaymentLifecycle.CancelOpenPaymentsAsync(
                _unitOfWork, _auditService, payments, OpenPaymentReason(kind), now, cancellationToken);
        }

        var refundRequested = new List<int>();
        var unappliedPriorReturns = priorNonWalletReturns;
        foreach (var payment in payments.Where(p => p.State == PaymentState.Succeeded).ToList())
        {
            var consumed = Math.Min(payment.Amount, unappliedPriorReturns);
            unappliedPriorReturns -= consumed;
            var remainingGatewayRefund = Math.Max(0m, payment.Amount - consumed);

            // Phase 17 (Batch 117): اگر کل مبلغ پرداخت قبلاً با مرجوعی جزئی برگشت داده شده، RefundPending دوباره ایجاد نمی‌شود.
            if (priorNonWalletReturns > 0m && remainingGatewayRefund <= 0m)
                continue;

            await PaymentLifecycle.RequestRefundAsync(
                _unitOfWork,
                _auditService,
                payment,
                now,
                reason,
                $"order reversal ({kind})",
                cancellationToken,
                _ledgerService,
                order,
                gatewayRefundOverride: priorNonWalletReturns > 0m ? remainingGatewayRefund : null,
                walletRefundOverride: (move is OrderMove.Cancel or OrderMove.Return)
                                      && (priorNonWalletReturns > 0m || (order.WalletAmountUsed > 0m && _walletService is not null))
                    ? remainingWalletRefundForLedger
                    : null);
            refundRequested.Add(payment.PaymentId);
        }

        if (move is OrderMove.Cancel or OrderMove.Return or OrderMove.LeaveInTransit)
        {
            var invoice = await _unitOfWork.Repository<Invoice>().FirstOrDefaultAsync(
                new Spec<Invoice>().Where(i => i.OrderId == order.OrderId).AsTracking(),
                cancellationToken);
            if (invoice is not null)
            {
                if (move == OrderMove.Cancel && invoice.Status is InvoiceStatus.Unpaid or InvoiceStatus.Overdue)
                    invoice.MarkCancelled(now, reason);
                else if (invoice.Status is InvoiceStatus.Paid or InvoiceStatus.Credited)
                    invoice.CreditRemaining(now, reason);
                else
                    invoice.MarkCancelled(now, reason);

                _unitOfWork.Repository<Invoice>().Update(invoice);
            }
        }

        // ---------------- ۶) حسابرسی ----------------

        if (move is OrderMove.Cancel or OrderMove.Return)
        {
            await _auditService.RecordAsync(
                move == OrderMove.Return ? "Order.Returned" : "Order.Cancelled",
                nameof(Order),
                order.OrderId.ToString(),
                $"amount={order.TotalAmount} | kind={kind} | from={previousStatus} | reason={reason} " +
                $"| refundRequested={(refundRequested.Count == 0 ? "none" : string.Join(",", refundRequested))} " +
                $"| cancelledPayments={cancelledOpenPayments} | cancelledPayouts={cancelledPayouts} | clawbackDebts={clawbackDebts} " +
                $"| stockNotReleasedForShippedGroups={(inTransitGroupIds.Count == 0 ? "none" : string.Join(",", inTransitGroupIds))}",
                cancellationToken);
        }

        if (refundRequested.Count > 0)
        {
            _logger.LogWarning(
                "Order {OrderId} reversed via {Kind} ({From} → {To}); payments {PaymentIds} are RefundPending and the money must be returned to the customer.",
                order.OrderId, kind, previousStatus, order.Status, refundRequested);
        }
        else
        {
            _logger.LogInformation(
                "Order {OrderId} reversed via {Kind} ({From} → {To}); no refund is owed.",
                order.OrderId, kind, previousStatus, order.Status);
        }

        return new OrderReversalResult(
            previousStatus,
            order.Status,
            refundRequested,
            cancelledOpenPayments,
            cancelledPayouts,
            clawbackDebts);
    }

    /// <summary>
    /// تصمیم دربارهٔ خودِ سفارش؛ برای وضعیت نامجاز همان خطای قاعدهٔ دامنه (<see cref="Order.Cancel"/> /
    /// <see cref="Order.MarkReturned"/>) داده می‌شود و هیچ‌چیز تغییر نمی‌کند.
    /// </summary>
    private static OrderMove ResolveOrderMove(Order order, OrderReversalKind kind)
    {
        switch (kind)
        {
            case OrderReversalKind.AdminReturn:
                if (order.Status != OrderStatus.Delivered)
                    throw new BusinessRuleViolationException("Only delivered orders can be returned.", "ORDER_INVALID_STATE");
                return OrderMove.Return;

            case OrderReversalKind.AdminRefund:
                return order.Status switch
                {
                    OrderStatus.Delivered => OrderMove.Return,
                    OrderStatus.Pending or OrderStatus.Processing => OrderMove.Cancel,
                    OrderStatus.Shipped => OrderMove.LeaveInTransit,
                    _ => OrderMove.AlreadyReversed
                };

            default:
                if (order.Status is OrderStatus.Shipped or OrderStatus.Delivered or OrderStatus.Returned)
                    throw new BusinessRuleViolationException("Cannot cancel shipped, delivered, or returned orders.", "ORDER_INVALID_STATE");

                // لغو دوباره بی‌اثر است: موجودی و کوپن دوباره برنمی‌گردند.
                return order.Status == OrderStatus.Cancelled ? OrderMove.AlreadyReversed : OrderMove.Cancel;
        }
    }

    private async Task ReleaseStockAsync(Order order, OrderSellerGroup group, CancellationToken cancellationToken)
    {
        foreach (var item in order.OrderItems.Where(i => BelongsTo(i, group)))
            await ReleaseRemainingStockAsync(item, cancellationToken);
    }

    /// <summary>
    /// Batch 64: بخشی از قلم ممکن است قبلاً با درخواست مرجوعی برگشته باشد. فقط باقی‌مانده آزاد می‌شود و
    /// همان مقدار به‌عنوان مرجوع ثبت می‌گردد تا بازگشت کامل بعدی موجودی را دوباره اضافه نکند.
    /// </summary>
    private async Task ReleaseRemainingStockAsync(OrderItem item, CancellationToken cancellationToken)
    {
        var remaining = item.Quantity - item.ReturnedQuantity;
        if (remaining <= 0)
            return;

        await _inventoryService.ReleaseAsync(item.ListingId, remaining, cancellationToken);
        item.RegisterReturn(remaining);
    }

    private static bool BelongsTo(OrderItem item, OrderSellerGroup group)
        => ReferenceEquals(item.OrderSellerGroup, group)
           || (item.OrderSellerGroupId is not null && item.OrderSellerGroupId == group.OrderSellerGroupId);

    /// <summary>
    /// تسویهٔ Pending لغو می‌شود. تسویهٔ Paid قابل لغو نیست: یک بدهی بازپس‌گیری برای فروشنده ثبت می‌شود (M7.12) که
    /// از تسویه‌های بعدی او کم می‌شود. تسویهٔ منفی ساخته نمی‌شود (سازندهٔ SellerPayout مبلغ منفی را رد می‌کند).
    /// </summary>
    private async Task<(int Cancelled, int Debts)> ReversePayoutsAsync(
        Order order,
        IReadOnlyCollection<OrderSellerGroup> groups,
        OrderMove move,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (groups.Count == 0)
            return (0, 0);

        var groupIds = groups.Select(g => g.OrderSellerGroupId).ToList();

        var payouts = await _unitOfWork.Repository<SellerPayout>().ListAsync(
            new Spec<SellerPayout>()
                .Where(p => p.OrderSellerGroupId != null && groupIds.Contains(p.OrderSellerGroupId.Value))
                .AsTracking(),
            cancellationToken);

        // Batch 64: مرجوعی‌های جزئی قبلی برای همین بسته‌ها بدهی ساخته‌اند؛ نباید در بازپس‌گیری کل تسویه
        // دوباره حساب شوند.
        var existingGroupDebts = await _unitOfWork.Repository<SellerDebt>().ListAsync(
            new Spec<SellerDebt>()
                .Where(d => d.OrderSellerGroupId != null && groupIds.Contains(d.OrderSellerGroupId.Value))
                .AsTracking(),
            cancellationToken);
        var debtsByGroup = existingGroupDebts
            .GroupBy(d => d.OrderSellerGroupId!.Value)
            .ToDictionary(g => g.Key, g => g.ToList());

        var what = move switch
        {
            OrderMove.Return => "returned",
            OrderMove.Cancel => "cancelled",
            _ => "refunded"
        };

        var cancelled = 0;
        var newDebts = new List<(SellerDebt Debt, SellerPayout Payout)>();

        foreach (var payout in payouts)
        {
            if (payout.Status == PayoutStatus.Pending)
            {
                payout.Cancel();
                _unitOfWork.Repository<SellerPayout>().Update(payout);

                // Batch 64: بدهی مرجوعی جزئیِ همین بسته هرگز پرداخت نشد (کل تسویه لغو شد)؛ بسته می‌شود تا
                // از تسویه‌های آینده بی‌دلیل کسر نشود.
                if (payout.OrderSellerGroupId is { } pendingGroupId
                    && debtsByGroup.TryGetValue(pendingGroupId, out var pendingDebts))
                {
                    foreach (var debt in pendingDebts.Where(d => !d.IsSettled && d.RemainingAmount > 0))
                    {
                        var waived = debt.RemainingAmount;
                        debt.ApplySettlement(waived, now);
                        _unitOfWork.Repository<SellerDebt>().Update(debt);

                        // Phase 17 (Batch 117): معکوس‌کردن سند SellerDebtCreated در دفتر مالی تا مطالبات فروشنده و آمادهٔ تسویه دقیق صفر شوند.
                        await _ledgerService.PostSellerDebtCancelledAsync(debt, waived, now, cancellationToken);
                    }
                }

                await _auditService.RecordAsync(
                    "SellerPayout.Cancelled",
                    nameof(SellerPayout),
                    payout.SellerPayoutId.ToString(),
                    $"seller={payout.SellerId} amount={payout.Amount} order={order.OrderId} ({what})",
                    cancellationToken);
                cancelled++;
            }
            else if (payout.Status == PayoutStatus.Paid)
            {
                // Batch 64: بخشی از سهم فروشنده ممکن است قبلاً با مرجوعی جزئی بدهی شده باشد.
                var alreadyClawedBack = payout.OrderSellerGroupId is { } paidGroupId
                                        && debtsByGroup.TryGetValue(paidGroupId, out var paidDebts)
                    ? paidDebts.Sum(d => d.OriginalAmount)
                    : 0m;

                var remaining = payout.Amount - alreadyClawedBack;
                if (remaining > 0)
                {
                    var debt = new SellerDebt
                    {
                        SellerId = payout.SellerId,
                        OrderSellerGroupId = payout.OrderSellerGroupId,
                        OriginalAmount = remaining,
                        Reason = $"Clawback for {what} order {order.OrderId} (Payout {payout.SellerPayoutId})",
                        CreatedAtUtc = now
                    };
                    await _unitOfWork.Repository<SellerDebt>().AddAsync(debt, cancellationToken);
                    newDebts.Add((debt, payout));
                }
            }
        }

        if (newDebts.Count > 0)
        {
            // Batch 44 (FIN-13): رکورد حسابرسی بدهی باید شناسهٔ واقعی خودِ بدهی را داشته باشد (پیش‌تر شناسهٔ فروشنده
            // ثبت می‌شد). شناسه فقط پس از ذخیره معلوم است؛ پس همین‌جا یک بار ذخیره می‌شود. هر مسیری که تسویهٔ Paid را
            // برمی‌گرداند (لغو/مرجوعی ادمین، برگشت وجه) درون تراکنش فراخوان است، پس شکست بعدی همه را برمی‌گرداند.
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            foreach (var (debt, payout) in newDebts)
            {
                // Batch 51 (FIN-07): بدهی بازپس‌گیری در همان تراکنش دفتر ثبت می‌شود (شناسهٔ بدهی پس از ذخیره معلوم است).
                await _ledgerService.PostSellerDebtCreatedAsync(debt, cancellationToken);

                await _auditService.RecordAsync(
                    "SellerDebt.Created",
                    nameof(SellerDebt),
                    debt.SellerDebtId.ToString(),
                    $"seller={debt.SellerId} order={order.OrderId} amount={debt.OriginalAmount} payoutId={payout.SellerPayoutId}",
                    cancellationToken);
            }
        }

        return (cancelled, newDebts.Count);
    }

    /// <summary>M7.13: سهمیهٔ کوپن سفارش لغوشده برمی‌گردد؛ پرچم روی سفارش از برگشت دوباره جلوگیری می‌کند.</summary>
    private async Task RestoreCouponQuotaAsync(Order order, CancellationToken cancellationToken)
    {
        if (!order.CouponId.HasValue || order.CouponQuotaRefunded)
            return;

        var coupon = await _unitOfWork.Repository<Coupon>().FirstOrDefaultAsync(
            new Spec<Coupon>().Where(c => c.CouponId == order.CouponId.Value).AsTracking(),
            cancellationToken);

        if (coupon is not null && coupon.UsedCount > 0)
        {
            coupon.UsedCount--;
            _unitOfWork.Repository<Coupon>().Update(coupon);
        }

        order.CouponQuotaRefunded = true;
    }

    private static string OpenPaymentReason(OrderReversalKind kind) => kind switch
    {
        OrderReversalKind.AbandonedOrder => "abandoned: order cancelled by timeout",
        OrderReversalKind.AdminReturn => "order returned",
        OrderReversalKind.AdminRefund => "order refunded",
        _ => "order cancelled"
    };
}