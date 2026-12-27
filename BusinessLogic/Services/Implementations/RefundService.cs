using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 85 — درخواست برگشت وجه، تأیید واریز بانکی و صف برگشت وجه.
/// </summary>
public sealed class RefundService : IRefundService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly ICurrentUserService _currentUser;
    private readonly IAuditService _auditService;
    private readonly IOrderReversalService _orderReversalService;
    private readonly ILedgerService _ledgerService;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RefundService> _logger;
    private readonly INotificationOutboxService? _outbox;

    public RefundService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        ICurrentUserService currentUser,
        IAuditService auditService,
        IOrderReversalService orderReversalService,
        ILedgerService ledgerService,
        TimeProvider timeProvider,
        ILogger<RefundService> logger,
        INotificationOutboxService? outbox = null)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _currentUser = currentUser;
        _auditService = auditService;
        _orderReversalService = orderReversalService;
        _ledgerService = ledgerService;
        _timeProvider = timeProvider;
        _logger = logger;
        _outbox = outbox;
    }

    // ==================== Phase 9 (R43) / Batch 41 — برگشت وجه ادمین ====================

    /// <summary>
    /// <b>درخواست</b> برگشت وجه توسط ادمین (Batch 42، FIN-12).
    ///
    /// این متد <b>پول را جابه‌جا نمی‌کند</b>: زرین‌پال برگشت خودکار ندارد و تنها راه واقعی برگشت، پنل بانکی است.
    ///   • پرداخت Succeeded ⇒ روال برگرداندن سفارش (<see cref="IOrderReversalService"/>: سفارش، بسته‌ها، موجودی،
    ///     کوپن، تسویه‌ها و بدهی‌ها) و RefundPending؛ پرداخت در صف برگشت وجه می‌ماند تا پس از واریز در بانک با
    ///     <see cref="ConfirmRefundAsync"/> و شمارهٔ پیگیری تأیید شود. هیچ میان‌بر Succeeded → Refunded وجود ندارد.
    ///   • اگر سفارش پرداخت موفق دیگری هم دارد (برداشت تکراری)، فقط همین پرداخت برمی‌گردد و سفارش دست نمی‌خورد.
    ///   • RefundPending یا هر وضعیت دیگری ⇒ 409 PAYMENT_NOT_REFUNDABLE (کلیک دوباره هرگز چیزی را دوباره ثبت نمی‌کند).
    /// </summary>
    public async Task<PaymentDto> RefundPaymentAsync(
        int paymentId,
        string? reason = null,
        CancellationToken cancellationToken = default)
    {
        await _unitOfWork.BeginTransactionAsync(cancellationToken);

        try
        {
            var payment = await _unitOfWork.Repository<Payment>()
                .FirstOrDefaultAsync(
                    new Spec<Payment>().Where(x => x.PaymentId == paymentId).AsTracking(),
                    cancellationToken);

            if (payment is null)
                throw new NotFoundException("پرداخت یافت نشد.", "PAYMENT_NOT_FOUND");

            if (payment.State == PaymentState.RefundPending)
                throw new ConflictException(
                    "برگشت وجه این پرداخت قبلاً درخواست شده است؛ پس از واریز در بانک آن را تأیید کنید (refund/confirm).",
                    "PAYMENT_NOT_REFUNDABLE");

            if (payment.State != PaymentState.Succeeded)
                throw new ConflictException(
                    $"فقط پرداخت موفق قابل برگشت است؛ وضعیت فعلی: {payment.State}.",
                    "PAYMENT_NOT_REFUNDABLE");

            // Batch 42: دلیل الزامی است (اعتبارسنج 422)؛ این فقط سد دوم برای فراخوان‌های بدون کنترلر است.
            if (string.IsNullOrWhiteSpace(reason))
                throw new UnprocessableEntityException("دلیل برگشت وجه الزامی است.", "VALIDATION_ERROR");

            var note = reason.Trim();
            var now = _timeProvider.GetUtcNow().UtcDateTime;

            var reversal = await RequestRefundAndReverseOrderAsync(payment, note, now, cancellationToken);

            await _auditService.RecordAsync(
                AdminRefundRequestedAction,
                nameof(Payment),
                payment.PaymentId.ToString(),
                $"admin refund request | amount={payment.Amount} | order={payment.OrderId?.ToString() ?? "none"} " +
                $"| orderStatus={reversal.OrderStatus} | cancelledPayouts={reversal.CancelledPayouts} " +
                $"| clawbackDebts={reversal.ClawbackDebts} | reason={note} | MONEY_NOT_RETURNED_YET=true",
                cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            _logger.LogWarning(
                "Refund of payment {PaymentId} requested by admin {AdminId}. Order status: {OrderStatus}, cancelled payouts: {Payouts}, clawback debts: {Debts}. Money must be returned in the bank and then confirmed.",
                payment.PaymentId, _currentUser.TryGetCurrentUserId(), reversal.OrderStatus, reversal.CancelledPayouts, reversal.ClawbackDebts);

            return ToDto(payment);
        }
        catch (DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw new ConflictException("تغییرات هم‌زمان رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }
        catch (DbUpdateException ex) when (IsConcurrencyOrUniqueConflict(ex))
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw new ConflictException("تغییرات هم‌زمان رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    /// <summary>آنچه برگشت وجه بر سر سفارش آورد؛ فقط برای AuditLog و لاگ.</summary>
    private sealed record RefundReversalOutcome(string OrderStatus, int CancelledPayouts, int ClawbackDebts);

    /// <summary>
    /// پرداخت موفق را به RefundPending می‌برد و سفارش مرتبط را از روال مشترک برمی‌گرداند.
    /// سفارشی که پرداخت موفق دیگری دارد برگردانده نمی‌شود: این برگشتِ یک برداشت تکراری است و سفارش هنوز پرداخت‌شده است.
    /// </summary>
    private async Task<RefundReversalOutcome> RequestRefundAndReverseOrderAsync(
        Payment payment,
        string note,
        DateTime now,
        CancellationToken cancellationToken)
    {
        const string source = "admin refund";

        if (payment.OrderId is null)
        {
            await PaymentLifecycle.RequestRefundAsync(_unitOfWork, _auditService, payment, now, note, source, cancellationToken, _ledgerService);
            return new RefundReversalOutcome("no-order", 0, 0);
        }

        var order = await _unitOfWork.Repository<Order>()
            .FirstOrDefaultAsync(
                new Spec<Order>()
                    .Where(o => o.OrderId == payment.OrderId.Value)
                    .Include(o => o.OrderItems)
                    .Include(o => o.SellerGroups)
                    .AsTracking(),
                cancellationToken);

        if (order is null)
        {
            await PaymentLifecycle.RequestRefundAsync(_unitOfWork, _auditService, payment, now, note, source, cancellationToken, _ledgerService);
            return new RefundReversalOutcome("order-missing", 0, 0);
        }

        var paidByAnotherPayment = await _unitOfWork.Repository<Payment>().AnyAsync(
            new Spec<Payment>().Where(p => p.OrderId == order.OrderId
                                        && p.PaymentId != payment.PaymentId
                                        && p.State == PaymentState.Succeeded),
            cancellationToken);

        if (paidByAnotherPayment)
        {
            _logger.LogWarning(
                "Refund for payment {PaymentId}: order {OrderId} is still paid by another payment; the order is left untouched.",
                payment.PaymentId, order.OrderId);

            // برداشت تکراری: اثر خودِ این پرداخت با order=null معکوس می‌شود تا سهم فروشندهٔ سفارش دوباره معکوس نشود.
            await PaymentLifecycle.RequestRefundAsync(_unitOfWork, _auditService, payment, now, note, source, cancellationToken, _ledgerService);
            return new RefundReversalOutcome($"{order.Status}-kept (paid by another payment)", 0, 0);
        }

        var result = await _orderReversalService.ReverseAsync(order, OrderReversalKind.AdminRefund, note, cancellationToken);
        _unitOfWork.Repository<Order>().Update(order);

        // روال مشترک هر پرداخت موفق سفارش (از جمله همین پرداخت) را RefundPending کرده است؛ این فقط سد دوم است.
        if (payment.State == PaymentState.Succeeded)
            await PaymentLifecycle.RequestRefundAsync(_unitOfWork, _auditService, payment, now, note, source, cancellationToken, _ledgerService, order);

        if (!result.OrderChanged)
        {
            // Shipped: نه لغو مجاز است نه مرجوعی. عمداً دست نمی‌زنیم و در حسابرسی ثبت می‌کنیم تا کسی تصور نکند فراموش شده.
            _logger.LogWarning(
                "Refund for payment {PaymentId}: order {OrderId} is {Status}; leaving status untouched.",
                payment.PaymentId, order.OrderId, order.Status);
        }

        return new RefundReversalOutcome(
            result.OrderChanged ? order.Status.ToString() : $"{order.Status}-untouched",
            result.CancelledPayouts,
            result.ClawbackDebts);
    }

    // ==================== Batch 42 (FIN-12, CEO-02) — صف برگشت وجه و صف بررسی ====================

    /// <summary>خلاصهٔ حسابرسیِ «ادمین برگشت وجه را درخواست کرد» (جدا از Payment.RefundRequested هر پرداخت).</summary>
    public const string AdminRefundRequestedAction = "Payment.AdminRefundRequested";


    /// <inheritdoc />
    public async Task<PaymentDto> ConfirmRefundAsync(
        int paymentId,
        ConfirmRefundRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // سد دوم پشت اعتبارسنج (422): بدون شمارهٔ پیگیری بانکی، برگشت پول قابل اثبات نیست.
        if (string.IsNullOrWhiteSpace(request.BankReference))
            throw new UnprocessableEntityException("شمارهٔ پیگیری بانکی برگشت وجه الزامی است.", "VALIDATION_ERROR");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var refundedAt = request.RefundedAtUtc?.ToUniversalTime();
        if (refundedAt > now.AddMinutes(5))
            throw new UnprocessableEntityException("تاریخ برگشت وجه نمی‌تواند در آینده باشد.", "VALIDATION_ERROR");

        await _unitOfWork.BeginTransactionAsync(cancellationToken);

        try
        {
            var payment = await _unitOfWork.Repository<Payment>()
                .FirstOrDefaultAsync(
                    new Spec<Payment>().Where(x => x.PaymentId == paymentId).AsTracking(),
                    cancellationToken);

            if (payment is null)
                throw new NotFoundException("پرداخت یافت نشد.", "PAYMENT_NOT_FOUND");

            if (payment.State != PaymentState.RefundPending)
                throw new ConflictException(
                    $"فقط پرداختِ در انتظار برگشت وجه قابل تأیید است؛ وضعیت فعلی: {payment.State}. ابتدا برگشت وجه را درخواست کنید.",
                    "PAYMENT_NOT_REFUND_PENDING");

            var reference = request.BankReference.Trim();
            var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();

            payment.ConfirmRefund(now, reference, note is null ? "refund confirmed" : $"refund confirmed: {note}", refundedAt);
            _unitOfWork.Repository<Payment>().Update(payment);

            // Flush the RowVersion-guarded Payment update first inside the open transaction so any concurrent
            // ConfirmRefundAsync fails with DbUpdateConcurrencyException before inserting a duplicate LedgerTransaction.
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            // Batch 51 (FIN-07): تأیید برگشت وجه یعنی پول واقعاً از حساب پلتفرم خارج شده است.
            await _ledgerService.PostRefundConfirmedAsync(payment, cancellationToken);

            // Batch 74 (N11): اگر برگشت وجه مربوط به سفارش است و پرداخت موفق دیگری ندارد، رسید را بستانکار کن.
            if (payment.OrderId.HasValue)
            {
                var otherSucceeded = await _unitOfWork.Repository<Payment>().AnyAsync(
                    new Spec<Payment>().Where(p => p.OrderId == payment.OrderId.Value
                                                && p.PaymentId != payment.PaymentId
                                                && p.State == PaymentState.Succeeded),
                    cancellationToken);

                if (!otherSucceeded)
                {
                    var invoice = await _unitOfWork.Repository<Invoice>().FirstOrDefaultAsync(
                        new Spec<Invoice>().Where(i => i.OrderId == payment.OrderId.Value).AsTracking(),
                        cancellationToken);
                    if (invoice is not null)
                    {
                        invoice.CreditRemaining(now, note ?? payment.RefundReason ?? "refund confirmed");
                        _unitOfWork.Repository<Invoice>().Update(invoice);
                    }
                }
            }

            await _auditService.RecordAsync(
                PaymentLifecycle.RefundedAction,
                nameof(Payment),
                payment.PaymentId.ToString(),
                $"refund confirmed | amount={payment.Amount} | order={payment.OrderId?.ToString() ?? "none"} " +
                $"| bankReference={payment.RefundReference} | refundedAtUtc={payment.RefundedAtUtc:O} " +
                $"| requestedAtUtc={payment.RefundRequestedAtUtc:O} | note={note ?? "none"} | MONEY_MOVED_MANUALLY=true",
                cancellationToken);

            if (_outbox is not null)
                await _outbox.EnqueuePaymentRefundConfirmedAsync(payment, cancellationToken);

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            await _unitOfWork.CommitTransactionAsync(cancellationToken);

            _logger.LogInformation(
                "Refund of payment {PaymentId} confirmed by admin {AdminId} with bank reference {Reference}.",
                payment.PaymentId, _currentUser.TryGetCurrentUserId(), payment.RefundReference);

            return ToDto(payment);
        }
        catch (DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw new ConflictException("تغییرات هم‌زمان رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }
        catch (DbUpdateException ex) when (IsConcurrencyOrUniqueConflict(ex))
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw new ConflictException("تغییرات هم‌زمان رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            throw;
        }
    }

    private static bool IsConcurrencyOrUniqueConflict(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            var name = current.GetType().Name;
            if (name == "SqlException" && ReadIntProperty(current, "Number") is 2601 or 2627 or 1205)
                return true;
            if (name == "SqliteException" && ReadIntProperty(current, "SqliteExtendedErrorCode") is 2067 or 1555)
                return true;
        }

        return false;
    }

    private static int? ReadIntProperty(object instance, string propertyName)
    {
        var prop = instance.GetType().GetProperty(propertyName);
        return prop?.GetValue(instance) is int value ? value : null;
    }

    /// <inheritdoc />
    public async Task<BusinessLogic.DTOs.Shared.PagedResult<PaymentDto>> GetRefundQueueAsync(
        int pageNumber,
        int pageSize,
        bool includeRefunded = false,
        CancellationToken cancellationToken = default)
    {
        (pageNumber, pageSize) = NormalizePaging(pageNumber, pageSize);

        var spec = new Spec<Payment>();
        if (includeRefunded)
        {
            // در انتظار اول (قدیمی‌ترین درخواست اول)، سپس برگشت‌داده‌شده‌ها (تازه‌ترین اول).
            spec.Where(p => p.State == PaymentState.RefundPending || p.State == PaymentState.Refunded)
                .OrderBy(p => p.State == PaymentState.RefundPending ? 0 : 1)
                .ThenBy(p => p.State == PaymentState.RefundPending ? p.RefundRequestedAtUtc : null)
                .ThenByDescending(p => p.RefundedAtUtc)
                .ThenBy(p => p.PaymentId);
        }
        else
        {
            spec.Where(p => p.State == PaymentState.RefundPending)
                .OrderBy(p => p.RefundRequestedAtUtc)
                .ThenBy(p => p.PaymentId);
        }

        var repository = _unitOfWork.Repository<Payment>();
        var total = await repository.CountAsync(spec, cancellationToken);
        var items = await repository.ListAsync(spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

        return new BusinessLogic.DTOs.Shared.PagedResult<PaymentDto>
        {
            Items = items.Select(p => ToDto(p)).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    private PaymentDto ToDto(Payment payment) => PaymentSupport.ToDto(_mapper, _currentUser, payment);
    private static (int PageNumber, int PageSize) NormalizePaging(int pageNumber, int pageSize) => PaymentSupport.NormalizePaging(pageNumber, pageSize);
}