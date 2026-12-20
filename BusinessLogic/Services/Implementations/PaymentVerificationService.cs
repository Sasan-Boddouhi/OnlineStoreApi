using Application.Common.Constants;
using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Options;
using AutoMapper;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 85 — تأیید پرداخت نزد درگاه، ثبت قطعی پس از برداشت، تطبیق پرداخت‌های رهاشده و صف بررسی دستی.
/// </summary>
public sealed class PaymentVerificationService : IPaymentVerificationService
{
    /// <summary>بستن بررسی دستی توسط ادمین.</summary>
    public const string ReviewResolvedAction = "Payment.ReviewResolved";

    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly IPaymentGateway _gateway;
    private readonly ICurrentUserService _currentUser;
    private readonly IAuditService _auditService;
    private readonly ILedgerService _ledgerService;
    private readonly TimeProvider _timeProvider;
    private readonly PaymentGatewaySettings _settings;
    private readonly ILogger<PaymentVerificationService> _logger;
    private readonly IReceiptNumberGenerator? _receiptNumberGenerator;
    private readonly INotificationOutboxService? _outbox;

    public PaymentVerificationService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        IPaymentGateway gateway,
        ICurrentUserService currentUser,
        IAuditService auditService,
        ILedgerService ledgerService,
        TimeProvider timeProvider,
        IOptions<PaymentGatewaySettings> settings,
        ILogger<PaymentVerificationService> logger,
        IReceiptNumberGenerator? receiptNumberGenerator = null,
        INotificationOutboxService? outbox = null)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _gateway = gateway;
        _currentUser = currentUser;
        _auditService = auditService;
        _ledgerService = ledgerService;
        _timeProvider = timeProvider;
        _settings = settings.Value;
        _logger = logger;
        _receiptNumberGenerator = receiptNumberGenerator;
        _outbox = outbox;
    }

    // ==================== Verify ====================

    public async Task<PaymentDto> VerifyAsync(string authority, CancellationToken cancellationToken = default)
    {
        var payment = await GetByAuthorityAsync(authority, cancellationToken);

        // Batch 57 (F-21): دسترسی مدیریتی به پرداخت با مجوز finance.read، نه نام نقش.
        var isAdmin = _currentUser.HasPermission(PermissionCodes.FinanceRead);
        var ownerVerified = false;

        if (!isAdmin)
        {
            var userId = _currentUser.TryGetCurrentUserId();
            if (userId is null)
                throw new ForbiddenException("دسترسی به این پرداخت مجاز نیست.", "PAYMENT_FORBIDDEN");

            var customer = await _unitOfWork.Repository<Customer>()
                .FirstOrDefaultAsync(new Spec<Customer>().Where(c => c.UserId == userId.Value), cancellationToken);

            if (customer is null || (payment.Order != null && payment.Order.CustomerId != customer.CustomerId))
                throw new ForbiddenException("این پرداخت متعلق به کاربر دیگری است.", "PAYMENT_FORBIDDEN");

            // Batch 43: کارت ماسک‌شده فقط وقتی به مشتری نشان داده می‌شود که مالکیت سفارش «مثبت» ثابت شده باشد
            // (پرداختِ بدون سفارش از بررسی بالا می‌گذرد ولی صاحبش معلوم نیست).
            ownerVerified = payment.Order is not null;
        }

        // تأیید دوبارهٔ پرداخت موفق، خطا نیست؛ همان نتیجه را برمی‌گردانیم.
        if (payment.State == PaymentState.Succeeded)
            return ownerVerified ? ToOwnerDto(payment) : ToDto(payment);

        var result = await VerifyWithGatewayAsync(payment, "verify");

        if (ownerVerified && result.CardPanMasked is null)
        {
            // مسیر تأیید ممکن است پرداخت را دوباره بارگذاری کرده باشد؛ کارت ماسک‌شده از ردیف ذخیره‌شده خوانده می‌شود.
            var stored = await _unitOfWork.Repository<Payment>().FirstOrDefaultAsync(
                new Spec<Payment>().Where(p => p.PaymentId == result.PaymentId), CancellationToken.None);
            result.CardPanMasked = stored?.CardPanMasked;
        }

        return result;
    }

    /// <summary>
    /// Batch 5 — مسیر واحد تأیید برای verify و webhook:
    ///  ۱) F-05/F-06: اگر سفارش دیگر قابل پرداخت نیست (لغو/منقضی/ارسال‌شده) یا پرداخت موفق دیگری دارد، Verify
    ///     صدا زده نمی‌شود؛ پرداخت با دلیل روشن Cancelled و در AuditLog (Payment.NotVerified) ثبت می‌شود و زرین‌پال
    ///     پولِ تأییدنشده را خودکار به خریدار برمی‌گرداند. → 409 ORDER_NOT_PAYABLE / ORDER_ALREADY_PAID
    ///  ۲) F-06 (رقابت): پیش از Verify، پرداخت «ادعا» می‌شود: پرداخت‌های باز دیگر سفارش لغو و خود پرداخت با
    ///     RowVersion به‌روزرسانی می‌شود، در یک تراکنش. از دو Verify هم‌زمان برای دو پرداخت یک سفارش فقط یکی به
    ///     درگاه می‌رسد؛ دیگری تعارض هم‌زمانی می‌گیرد و پس از بارگذاری دوباره رد می‌شود.
    ///  ۳) F-07: Verified/AlreadyVerified ⇒ ثبت قطعی (Batch 4b). Rejected ⇒ Failed. TransientError ⇒ پرداخت
    ///     Pending می‌ماند و 503 PAYMENT_VERIFY_RETRY با Retry-After؛ تکرار بعدی idempotent است (101 ⇒ موفق).
    /// </summary>
    /// <param name="payment">پرداخت ردیابی‌شده.</param>
    /// <param name="source">منشأ تأیید برای AuditLog (verify، webhook، reconciliation، …).</param>
    /// <param name="gatewayReportsCaptured">
    /// Batch 43: استعلام درگاه گفته این Authority قبلاً Verify شده و پول برداشته شده است. مثل «Verify آغازشده» رفتار
    /// می‌شود: حتی اگر سفارش دیگر قابل پرداخت نباشد، Verify تکرار می‌شود تا برداشت ثبت شود (Succeeded + بررسی/برگشت وجه).
    /// </param>
    private async Task<PaymentDto> VerifyWithGatewayAsync(Payment payment, string source, bool gatewayReportsCaptured = false)
    {
        var ct = CancellationToken.None;
        const int maxClaimAttempts = 2;

        for (var attempt = 1; ; attempt++)
        {
            if (payment.State == PaymentState.Succeeded)
                return ToDto(payment);

            var payments = payment.OrderId is null
                ? new List<Payment> { payment }
                : await ListOrderPaymentsAsync(payment.OrderId.Value, ct);
            var order = payment.OrderId is null
                ? null
                : await _unitOfWork.Repository<Order>().FirstOrDefaultAsync(
                    new Spec<Order>().Where(o => o.OrderId == payment.OrderId.Value).AsTracking(), ct);

            var unresolved = PaymentLifecycle.FindUnresolvedVerifications(payments);
            var verifyAlreadyStarted = unresolved.Contains(payment.PaymentId);

            var refusal = order is null ? null : GetPayabilityRefusal(order, payments, payment);
            if (refusal is not null && !verifyAlreadyStarted && !gatewayReportsCaptured)
                await RefuseVerificationAsync(payment, refusal.Value.Code, refusal.Value.Message, source);

            if (payment.State != PaymentState.Pending)
                throw new ConflictException(
                    "این پرداخت در وضعیت قابل تأیید نیست.",
                    "PAYMENT_NOT_VERIFIABLE");

            if (unresolved.Any(id => id != payment.PaymentId))
                throw new ServiceUnavailableException(
                    "پرداخت دیگری از همین سفارش در حال تأیید است؛ کمی بعد دوباره تلاش کنید.",
                    "PAYMENT_VERIFY_RETRY",
                    _settings.VerifyRetryAfterSeconds);

            // اگر Verify این پرداخت قبلاً آغاز شده بود (پاسخ نامعلوم)، شاید پول برداشته شده باشد؛ حتی اگر سفارش
            // دیگر قابل پرداخت نباشد، تکرار Verify تنها راه دانستن است (101 ⇒ ثبت Succeeded + بررسی دستی/برگشت).
            if (await TryClaimForVerificationAsync(payment, payments, source, releaseSiblings: refusal is null, attempt < maxClaimAttempts))
                break;

            payment = await GetByAuthorityAsync(payment.TransactionId!, ct);
        }

        var verification = await _gateway.VerifyAsync(payment.TransactionId!, payment.Amount, ct);

        switch (verification.Outcome)
        {
            case PaymentVerificationOutcome.Verified:
            case PaymentVerificationOutcome.AlreadyVerified:
                // Batch 4b: از اینجا پول برداشته شده است؛ ثبت پرداخت نباید شکست بخورد.
                return await CompleteCapturedPaymentAsync(payment, verification, source);

            case PaymentVerificationOutcome.Rejected:
                return await MarkVerificationRejectedAsync(payment, verification);

            default:
                await AuditAsync(
                    PaymentLifecycle.VerificationPendingAction,
                    payment.PaymentId,
                    $"source={source} | code={verification.ErrorCode} | {verification.ErrorMessage}",
                    ct);
                await _unitOfWork.SaveChangesAsync(ct);

                _logger.LogWarning(
                    "Payment {PaymentId} verification outcome unknown ({Code}); left Pending for retry",
                    payment.PaymentId, verification.ErrorCode);

                throw new ServiceUnavailableException(
                    "نتیجهٔ تأیید پرداخت هنوز از درگاه دریافت نشده است. پرداخت شما ثبت مانده است؛ چند ثانیه بعد دوباره تلاش کنید.",
                    "PAYMENT_VERIFY_RETRY",
                    _settings.VerifyRetryAfterSeconds);
        }
    }

    /// <summary>
    /// سفارش برای این پرداخت قابل پرداخت است؟ پاسخ null یعنی بله.
    /// «پرداخت‌شده» یعنی پرداخت Succeeded دارد (نه فقط وضعیت Processing): سفارش Processing بدون پرداخت
    /// موفق (تأیید ادمین پیش از Batch 7) هنوز قابل پرداخت است و تضمین Batch 4b برای آن برقرار می‌ماند.
    /// </summary>
    private static (string Code, string Message)? GetPayabilityRefusal(
        Order order, IReadOnlyList<Payment> payments, Payment? payment)
        => PaymentSupport.GetPayabilityRefusal(order, payments, payment);

    /// <summary>
    /// F-05/F-06: Verify صدا زده نمی‌شود. پرداخت باز با دلیل Cancelled می‌شود (پول تأییدنشده را زرین‌پال
    /// خودکار برمی‌گرداند) و تلاش در AuditLog ثبت می‌شود؛ سپس 409.
    /// </summary>
    private async Task RefuseVerificationAsync(Payment payment, string code, string message, string source)
    {
        var ct = CancellationToken.None;
        var reason = $"not verified: {code} (order {payment.OrderId}); the gateway returns the unverified payment to the payer";

        if (PaymentLifecycle.IsOpen(payment))
        {
            payment.TransitionTo(PaymentState.Cancelled, reason, _timeProvider.GetUtcNow().UtcDateTime);
            _unitOfWork.Repository<Payment>().Update(payment);
        }

        await AuditAsync(
            PaymentLifecycle.NotVerifiedAction,
            payment.PaymentId,
            $"source={source} | {reason} | paymentState={payment.State} | amount={payment.Amount}",
            ct);
        await _unitOfWork.SaveChangesAsync(ct);

        _logger.LogWarning(
            "Payment {PaymentId} was not verified: {Code}. Gateway Verify was not called.", payment.PaymentId, code);

        throw new ConflictException(message, code);
    }

    /// <summary>
    /// «ادعای» پرداخت پیش از Verify، در یک تراکنش: پرداخت‌های باز دیگر همین سفارش لغو می‌شوند (حداکثر یک پرداخت
    /// به درگاه می‌رسد)، خود پرداخت با کنترل RowVersion به‌روزرسانی می‌شود و «تأیید آغازشده» روی خودِ پرداخت
    /// (<see cref="Payment.VerifyStartedAtUtc"/>، Batch 41/FIN-11) نوشته می‌شود؛ رکورد Payment.VerificationStarted در
    /// AuditLog فقط مدرک است. تعارض هم‌زمانی ⇒ false (یک بار دیگر با دادهٔ تازه) یا در تلاش آخر 503 قابل تکرار.
    /// </summary>
    private async Task<bool> TryClaimForVerificationAsync(
        Payment payment,
        IReadOnlyList<Payment> payments,
        string source,
        bool releaseSiblings,
        bool canRetry)
    {
        var ct = CancellationToken.None;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;

            if (releaseSiblings)
            {
                await PaymentLifecycle.CancelOpenPaymentsAsync(
                    _unitOfWork,
                    _auditService,
                    payments.Where(p => p.PaymentId != payment.PaymentId),
                    $"superseded: payment {payment.PaymentId} of the same order is being verified",
                    now,
                    ct);
            }

            // اولین آغاز نگه داشته می‌شود؛ تکرار Verify همان لحظهٔ نخست را دارد.
            payment.VerifyStartedAtUtc ??= now;
            _unitOfWork.Repository<Payment>().Update(payment);
            await AuditAsync(
                PaymentLifecycle.VerificationStartedAction,
                payment.PaymentId,
                $"source={source} | order={payment.OrderId} | amount={payment.Amount} IRR",
                ct);

            await _unitOfWork.SaveChangesAsync(ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            await _unitOfWork.RollbackTransactionAsync(ct);
            _logger.LogWarning(ex,
                "Concurrent change while claiming payment {PaymentId} for verification via {Source}", payment.PaymentId, source);

            if (canRetry)
                return false;

            throw new ServiceUnavailableException(
                "پرداخت دیگری از همین سفارش هم‌زمان در حال تأیید است؛ کمی بعد دوباره تلاش کنید.",
                "PAYMENT_VERIFY_RETRY",
                _settings.VerifyRetryAfterSeconds);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }
    }

    /// <summary>F-07: فقط ردِ قطعی درگاه پرداخت را Failed می‌کند.</summary>
    private async Task<PaymentDto> MarkVerificationRejectedAsync(Payment payment, PaymentVerificationResult verification)
    {
        var ct = CancellationToken.None;

        payment.TransitionTo(PaymentState.Failed, verification.ErrorMessage ?? verification.ErrorCode, _timeProvider.GetUtcNow().UtcDateTime);
        _unitOfWork.Repository<Payment>().Update(payment);
        await AuditAsync("Payment.Failed", payment.PaymentId, verification.ErrorCode, ct);

        try
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // درخواست رقیب هم‌زمان همین پرداخت را ثبت کرده است (مثلاً تأیید موفق تکراری)؛ همان را برگردان.
            _logger.LogWarning(ex, "Concurrent update while failing payment {PaymentId}; reloading", payment.PaymentId);
            var reloaded = await GetByAuthorityAsync(payment.TransactionId!, ct);
            if (reloaded.State == PaymentState.Succeeded)
                return ToDto(reloaded);
            throw;
        }

        _logger.LogWarning(
            "Payment {PaymentId} failed verification: {Code}", payment.PaymentId, verification.ErrorCode);

        // عمداً موجودی آزاد نمی‌شود: کاربر باید بتواند دوباره تلاش کند.
        // آزادسازی رزرو فقط با لغو صریح سفارش انجام می‌شود.
        throw new ConflictException(
            verification.ErrorMessage ?? "پرداخت تأیید نشد.",
            verification.ErrorCode ?? "PAYMENT_VERIFICATION_FAILED");
    }

    // ==================== Webhook ====================
    // Batch 58 (N10/PM-09): endpoint و امضای webhook حذف شدند. وضعیت پرداخت فقط از مسیر Verify/تطبیق ثبت می‌شود.

    private async Task<Payment> GetByAuthorityAsync(string authority, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(authority))
            throw new BusinessException("شناسهٔ پرداخت ارسال نشده است.", "AUTHORITY_REQUIRED");

        var payment = await _unitOfWork.Repository<Payment>()
            .FirstOrDefaultAsync(
                new Spec<Payment>()
                    .Where(p => p.TransactionId == authority)
                    .Include(p => p.Order)
                    .AsTracking(),
                cancellationToken);

        if (payment is null)
            throw new NotFoundException("پرداخت یافت نشد.", "PAYMENT_NOT_FOUND");

        return payment;
    }

    // ==================== Batch 4b: پس از برداشت پول ====================

    /// <summary>
    /// Batch 4b — درگاه پول را برداشته است؛ از این نقطه هیچ خطایی نباید ثبت پرداخت را برگرداند.
    ///
    ///  1) Payment با مرجع درگاه در تراکنش مستقل Succeeded ذخیره می‌شود.
    ///  2) سفارش، گروه‌ها و فاکتور در تراکنش دوم و به‌صورت idempotent همگام می‌شوند؛
    ///     شکست این گام پرداخت ثبت‌شده را برنمی‌گرداند.
    ///  3) هر ناسازگاری واقعی با سطح Error لاگ و با عنوان Payment.ReviewRequired در AuditLog
    ///     ثبت می‌شود تا دستی بررسی شود؛ پاسخ به مشتری همچنان موفق است.
    ///
    /// عمداً CancellationToken.None: قطع اتصال مشتری (RequestAborted) نباید ثبت پولی را که
    /// گرفته شده نیمه‌کاره بگذارد.
    /// </summary>
    private async Task<PaymentDto> CompleteCapturedPaymentAsync(
        Payment payment, PaymentVerificationResult verification, string source)
    {
        var issues = new List<string>();
        var referenceId = verification.ReferenceId;

        payment = await PersistCapturedPaymentAsync(payment, verification, source, issues);

        if (payment.State == PaymentState.Succeeded)
            await SyncOrderAfterCaptureAsync(payment, issues);

        if (issues.Count > 0)
            await RecordReviewRequiredAsync(payment, referenceId, source, issues);

        _logger.LogInformation(
            "Payment {PaymentId} captured for order {OrderId} via {Source}", payment.PaymentId, payment.OrderId, source);

        return ToDto(payment);
    }

    /// <summary>
    /// گام ۱: فقط خود پرداخت ذخیره می‌شود. اگر درخواست رقیب (redirect/webhook) هم‌زمان همین
    /// پرداخت را ثبت کرده باشد، نسخهٔ تازه بارگذاری و همان برگردانده می‌شود.
    /// </summary>
    private async Task<Payment> PersistCapturedPaymentAsync(
        Payment payment, PaymentVerificationResult verification, string source, List<string> issues)
    {
        var ct = CancellationToken.None;
        const int maxAttempts = 3;
        var referenceId = verification.ReferenceId;

        for (var attempt = 1; ; attempt++)
        {
            // درخواست رقیب پیش‌تر ثبت کرده است ⇒ کار ما تمام است.
            if (payment.State is PaymentState.Succeeded or PaymentState.RefundPending or PaymentState.Refunded)
                return payment;

            if (payment.State != PaymentState.Pending)
            {
                // ماشین حالت پرداخت اجازهٔ Failed/Cancelled → Succeeded نمی‌دهد؛ پول گرفته شده ولی
                // رکورد در وضعیت پایانی دیگری است. فقط بررسی دستی می‌تواند تصمیم بگیرد.
                issues.Add($"gateway captured money but payment was already {payment.State}");
                return payment;
            }

            payment.GatewayReference = referenceId;
            // Batch 43 (FIN-07): کارمزد و کارت ماسک‌شده از همان پاسخ Verify، در همان ذخیره‌ای که پرداخت Succeeded می‌شود.
            payment.RecordGatewayDetails(verification.Fee, verification.FeeType, verification.CardPanMasked);
            payment.TransitionTo(PaymentState.Succeeded, _timeProvider.GetUtcNow().UtcDateTime);
            await AuditAsync("Payment.Succeeded", payment.PaymentId, referenceId, ct);
            _unitOfWork.Repository<Payment>().Update(payment);

            await _unitOfWork.BeginTransactionAsync(ct);
            try
            {
                await _unitOfWork.SaveChangesAsync(ct);
                await _unitOfWork.CommitTransactionAsync(ct);
                return payment;
            }
            catch (DbUpdateConcurrencyException ex) when (attempt < maxAttempts)
            {
                // Rollback، ChangeTracker را هم پاک می‌کند؛ بارگذاری بعدی از دیتابیس است.
                await _unitOfWork.RollbackTransactionAsync(ct);
                _logger.LogWarning(ex,
                    "Concurrent update while recording captured payment {PaymentId} via {Source} (attempt {Attempt}); reloading.",
                    payment.PaymentId, source, attempt);

                payment = await GetByAuthorityAsync(payment.TransactionId!, ct);
            }
            catch (Exception ex)
            {
                await _unitOfWork.RollbackTransactionAsync(ct);
                _logger.LogCritical(ex,
                    "Gateway captured money but payment {PaymentId} (authority {Authority}, reference {Reference}) could not be recorded via {Source}.",
                    payment.PaymentId, payment.TransactionId, referenceId, source);
                throw;
            }
        }
    }

    /// <summary>
    /// گام ۲: همگام‌سازی idempotent سفارش با پرداخت موفق.
    ///  • سفارش Pending → Processing؛ سفارش Processing/Shipped/Delivered دست نمی‌خورد.
    ///  • گروه Pending کمیسیون می‌گیرد (Pending → Processing)؛ گروهی که قبلاً کمیسیون گرفته رد می‌شود.
    ///  • فاکتور Paid می‌شود.
    /// هیچ متد دامنه‌ای خارج از گذار مجازش صدا زده نمی‌شود؛ هر وضعیت غیرمنتظره به‌جای
    /// InvalidOperationException به فهرست بررسی دستی اضافه می‌شود.
    /// </summary>
    private async Task SyncOrderAfterCaptureAsync(Payment payment, List<string> issues)
    {
        if (payment.OrderId is null)
            return;

        var ct = CancellationToken.None;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            var order = await _unitOfWork.Repository<Order>()
                .FirstOrDefaultAsync(
                    new Spec<Order>()
                        .Where(o => o.OrderId == payment.OrderId.Value)
                        .Include(o => o.SellerGroups)
                        .AsTracking(),
                    ct);

            if (order is null)
            {
                issues.Add($"order {payment.OrderId} not found");
                await _unitOfWork.RollbackTransactionAsync(ct);
                return;
            }

            // Batch 5 (F-06): درگاه پول دوم را برای سفارشی برداشته که قبلاً پرداخت شده (فقط اگر Verify پیش از گارد آغاز شده بود)؛
            // ثبت Succeeded می‌ماند (Batch 4b) و برگشت آن به بررسی دستی می‌رود (برگشت وجه ادمین، Batch 41: سفارش دست نمی‌خورد).
            var otherSucceeded = await _unitOfWork.Repository<Payment>().AnyAsync(
                new Spec<Payment>().Where(p => p.OrderId == order.OrderId
                                            && p.PaymentId != payment.PaymentId
                                            && p.State == PaymentState.Succeeded),
                ct);
            if (otherSucceeded)
                issues.Add($"order {order.OrderId} already had another succeeded payment; this capture needs a refund");

            var previousStatus = order.Status;
            ApplyPaidStatus(order, issues);
            // Batch 62: زمان اولین برداشت موفق.
            var paidNow = _timeProvider.GetUtcNow().UtcDateTime;
            order.MarkPaid(paidNow);
            _unitOfWork.Repository<Order>().Update(order);

            if (order.Status != previousStatus)
            {
                var historyRepo = _unitOfWork.Repository<OrderStatusHistory>();
                if (historyRepo is not null)
                {
                    await historyRepo.AddAsync(new OrderStatusHistory
                    {
                        OrderId = order.OrderId,
                        FromStatus = previousStatus,
                        ToStatus = order.Status,
                        Note = "پرداخت تأیید و سفارش وارد مرحلهٔ پردازش شد.",
                        ChangedAtUtc = paidNow
                    }, ct);
                }
            }

            var invoice = await _unitOfWork.Repository<Invoice>()
                .FirstOrDefaultAsync(
                    new Spec<Invoice>().Where(i => i.OrderId == order.OrderId).AsTracking(),
                    ct);

            if (invoice is not null && invoice.Status != InvoiceStatus.Paid)
            {
                invoice.MarkAsPaid(_timeProvider.GetUtcNow().UtcDateTime);
                _unitOfWork.Repository<Invoice>().Update(invoice);
            }

            // Batch 51 (FIN-07): سند برداشت در همان تراکنش همگام‌سازی سفارش ثبت می‌شود.
            // برداشت تکراری (سفارش از قبل پرداخت‌شده) اثر خودش را دارد و هنگام برگشت وجه با order=null معکوس می‌شود.
            if (!otherSucceeded)
            {
                await _ledgerService.PostPaymentCapturedAsync(order, payment, ct);
                if (_outbox is not null)
                    await _outbox.EnqueueOrderPaidAsync(order, payment.Amount, ct);
            }

            await _unitOfWork.SaveChangesAsync(ct);
            await _unitOfWork.CommitTransactionAsync(ct);
        }
        catch (Exception ex)
        {
            // پرداخت در گام ۱ ثبت شده است؛ شکست این گام فقط بررسی دستی می‌خواهد.
            await _unitOfWork.RollbackTransactionAsync(ct);
            _logger.LogError(ex,
                "Order sync failed after captured payment {PaymentId} for order {OrderId}.",
                payment.PaymentId, payment.OrderId);
            issues.Add($"order sync failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>گذارهای سفارش و گروه‌ها پس از پرداخت؛ هرگز پرتاب نمی‌کند.</summary>
    private static void ApplyPaidStatus(Order order, List<string> issues)
    {
        var wasPending = order.Status == OrderStatus.Pending;

        switch (order.Status)
        {
            case OrderStatus.Pending:
                order.Confirm();
                break;

            case OrderStatus.Processing:
                // مثلاً تأیید ادمین پیش از پرداخت؛ سفارش همین حالا در وضعیت هدف است.
                break;

            case OrderStatus.Shipped:
            case OrderStatus.Delivered:
                // ارسال پیش از ثبت این پرداخت: دادهٔ پیش از Batch 4 یا پرداخت تکراری.
                issues.Add($"order was {order.Status} before this payment was captured");
                return;

            default:
                // Cancelled/Returned: پول گرفته شده برای سفارشی که انجام نمی‌شود ⇒ برگشت دستی.
                issues.Add($"order was {order.Status}; captured money needs a manual refund");
                return;
        }

        foreach (var group in order.SellerGroups.OrderBy(g => g.OrderSellerGroupId))
        {
            switch (group.Status)
            {
                case SellerGroupStatus.Pending:
                    group.ApplyCommission();
                    break;

                case SellerGroupStatus.Processing:
                    // کمیسیون قبلاً (هنگام تأیید) قفل شده است.
                    break;

                case SellerGroupStatus.Shipped:
                case SellerGroupStatus.Delivered:
                    if (wasPending)
                        issues.Add($"group {group.OrderSellerGroupId} was {group.Status} while the order was unpaid");
                    break;

                default:
                    issues.Add($"group {group.OrderSellerGroupId} was {group.Status}; its share of the payment needs a manual refund");
                    break;
            }
        }
    }

    /// <summary>
    /// گام ۳: ناسازگاری‌ها با سطح Error لاگ و در AuditLog (Payment.ReviewRequired) ثبت می‌شوند.
    /// اگر حتی این ذخیره شکست بخورد، لاگ Critical تنها رد باقی‌مانده است و پاسخ همچنان موفق است.
    /// </summary>
    private async Task RecordReviewRequiredAsync(
        Payment payment, string? referenceId, string source, IReadOnlyList<string> issues)
    {
        var details = $"source={source} | order={payment.OrderId?.ToString() ?? "none"} | amount={payment.Amount} " +
                      $"| reference={referenceId} | paymentState={payment.State} | issues: {string.Join("; ", issues)}";

        // Batch 5: برچسب صریح برای گردش‌کار برگشت وجه (Batch 8).
        if (issues.Any(i => i.Contains("refund", StringComparison.OrdinalIgnoreCase)))
            details += " | refundNeeded=true";

        _logger.LogError(
            "Captured payment {PaymentId} needs manual review: {Details}", payment.PaymentId, details);

        try
        {
            await AuditAsync("Payment.ReviewRequired", payment.PaymentId, details, CancellationToken.None);
            await _unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex,
                "Could not record manual-review entry for captured payment {PaymentId}: {Details}",
                payment.PaymentId, details);
        }

        // Batch 42 (FIN-12): همان مشکل روی خودِ پرداخت هم علامت می‌خورد تا در صف بررسی (GET payments/review) دیده شود.
        // ذخیرهٔ جدا: اگر این شکست بخورد، رکورد حسابرسیِ بالا از دست نمی‌رود.
        try
        {
            payment.FlagForReview(_timeProvider.GetUtcNow().UtcDateTime, details);
            _unitOfWork.Repository<Payment>().Update(payment);
            await _unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex,
                "Could not flag captured payment {PaymentId} for review; only the audit entry exists: {Details}",
                payment.PaymentId, details);
        }
    }

    private Task<Invoice> EnsureInvoiceAsync(Order order, CancellationToken cancellationToken)
        => PaymentSupport.EnsureInvoiceAsync(_unitOfWork, _receiptNumberGenerator, _timeProvider, order, cancellationToken);

    /// <inheritdoc />
    public async Task<BusinessLogic.DTOs.Shared.PagedResult<PaymentReviewDto>> GetReviewQueueAsync(
        int pageNumber,
        int pageSize,
        bool includeResolved = false,
        CancellationToken cancellationToken = default)
    {
        (pageNumber, pageSize) = NormalizePaging(pageNumber, pageSize);

        var spec = new Spec<Payment>();
        if (includeResolved)
        {
            spec.Where(p => p.ReviewRequiredAtUtc != null)
                .OrderBy(p => p.ReviewResolvedAtUtc == null ? 0 : 1)
                .ThenBy(p => p.ReviewRequiredAtUtc)
                .ThenBy(p => p.PaymentId);
        }
        else
        {
            spec.Where(p => p.ReviewRequiredAtUtc != null && p.ReviewResolvedAtUtc == null)
                .OrderBy(p => p.ReviewRequiredAtUtc)
                .ThenBy(p => p.PaymentId);
        }

        var repository = _unitOfWork.Repository<Payment>();
        var total = await repository.CountAsync(spec, cancellationToken);
        var items = await repository.ListAsync(spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

        return new BusinessLogic.DTOs.Shared.PagedResult<PaymentReviewDto>
        {
            Items = items.Select(p => _mapper.Map<PaymentReviewDto>(p)).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    /// <inheritdoc />
    public async Task<PaymentReviewDto> ResolveReviewAsync(
        int paymentId,
        string note,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(note))
            throw new UnprocessableEntityException("شرح بررسی الزامی است.", "VALIDATION_ERROR");

        var payment = await _unitOfWork.Repository<Payment>()
            .FirstOrDefaultAsync(
                new Spec<Payment>().Where(x => x.PaymentId == paymentId).AsTracking(),
                cancellationToken);

        if (payment is null)
            throw new NotFoundException("پرداخت یافت نشد.", "PAYMENT_NOT_FOUND");

        if (!payment.IsReviewOpen)
            throw new ConflictException("این پرداخت بررسیِ بازی ندارد.", "PAYMENT_REVIEW_NOT_OPEN");

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var adminId = _currentUser.TryGetCurrentUserId();
        payment.ResolveReview(now, adminId, note.Trim());
        _unitOfWork.Repository<Payment>().Update(payment);

        await _auditService.RecordAsync(
            ReviewResolvedAction,
            nameof(Payment),
            payment.PaymentId.ToString(),
            $"order={payment.OrderId?.ToString() ?? "none"} | amount={payment.Amount} | paymentState={payment.State} " +
            $"| flaggedAtUtc={payment.ReviewRequiredAtUtc:O} | note={note.Trim()}",
            cancellationToken);

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("تغییرات هم‌زمان رخ داده است. لطفاً دوباره تلاش کنید.", "CONCURRENCY_CONFLICT");
        }

        return _mapper.Map<PaymentReviewDto>(payment);
    }

    // ==================== Batch 43 (FIN-05) — تطبیق پرداخت با درگاه ====================
    //
    // منطق پول (هر ردیف: پاسخ استعلام درگاه × وضعیت پرداخت Pending و سفارش):
    //   • PaidNotVerified + سفارش قابل پرداخت        ⇒ مسیر Verify موجود (برداشت، Succeeded، سفارش Processing).
    //   • Verified (پول قبلاً برداشته شده)             ⇒ همیشه مسیر Verify (پاسخ 101): پولِ برداشته‌شده باید Succeeded ثبت شود؛
    //                                                    اگر سفارش دیگر قابل پرداخت نیست، همان مسیر موجودِ «برداشت برای
    //                                                    سفارش لغوشده»: Succeeded + صف بررسی با refundNeeded=true.
    //   • PaidNotVerified + سفارش ناپرداختنی          ⇒ Verify صدا زده نمی‌شود (پولی برداشته نمی‌شود)؛ پرداخت لغو و به صف
    //                                                    بررسی می‌رود؛ پولِ تأییدنشده را درگاه خودش به خریدار برمی‌گرداند.
    //                                                    عمداً refundNeeded=true ندارد: پولی نزد ما نیست که دستی برگردد.
    //   • NotPaid                                     ⇒ جاب: لغو (مثل قبل). ادمین: دست نمی‌زند (شاید خریدار هنوز در بانک است).
    //   • Unknown                                     ⇒ Pending می‌ماند؛ جاب یک بار به صف بررسی می‌فرستد و در اجرای بعد دوباره می‌پرسد.
    //   • استعلام خاموش (EnableInquiry=false، پیش‌فرض تا پاسخ N2) ⇒ جاب هرگز Verify نمی‌کند. Batch 43b: زرین‌پال فقط با
    //     Verify خودِ ما برداشت می‌کند، پس پرداخت کهنه‌ای که Verify آن هرگز آغاز نشده مثل قبل لغو می‌شود (بدون صف بررسی؛
    //     پول تأییدنشده را درگاه برمی‌گرداند). Verify آغازشده با نتیجهٔ نامعلوم Pending می‌ماند و یک بار به صف بررسی
    //     می‌رود. Batch 43c: جاب سفارش‌های رهاشده هم همین قاعده را دارد (پرداختِ هرگز Verify‌نشده لغو، سپس سفارش لغو و
    //     موجودی آزاد؛ بدون علامت)، پس نتیجه به ترتیب اجرای دو جاب وابسته نیست. ادمین با verify-by-authority
    //     همان مسیر Verify را اجرا می‌کند (پرداخت‌شده ⇒ برداشت؛ پرداخت‌نشده ⇒ Failed).
    //   • پرداختی که Verify آن قبلاً آغاز شده (VerifyStartedAtUtc) هرگز اینجا لغو نمی‌شود: Verified / PaidNotVerified با
    //     سفارش قابل پرداخت ⇒ مسیر Verify؛ بقیه ⇒ Pending می‌ماند و یک بار علامت می‌خورد (رفتار Batch 5/41).
    //   • پرداخت بسته (Cancelled/Failed) که درگاه آن را Verified می‌گوید ⇒ وضعیت عوض نمی‌شود (ماشین حالت اجازه نمی‌دهد)،
    //     ولی با refundNeeded=true به صف بررسی می‌رود: پولی برداشته شده که ثبت نشده است.

    /// <summary>منشأ «تطبیق خودکار» در AuditLog (جاب پرداخت‌های رهاشده).</summary>
    public const string ReconciliationSource = "reconciliation";

    /// <summary>منشأ «تطبیق دستی ادمین» در AuditLog.</summary>
    public const string AdminVerifySource = "admin verify-by-authority";

    /// <summary>رکورد حسابرسیِ اقدام ادمین <c>POST payments/verify-by-authority</c>.</summary>
    public const string VerifyByAuthorityAction = "Payment.VerifyByAuthority";

    /// <summary>قواعدی که بین جاب و اقدام ادمین فرق می‌کنند.</summary>
    /// <param name="Source">منشأ در AuditLog.</param>
    /// <param name="AskGateway">پیش از تصمیم از درگاه استعلام شود.</param>
    /// <param name="CancelWhenNotPaid">پرداختِ «پرداخت‌نشده» لغو شود (فقط جاب پرداخت‌های رهاشده).</param>
    /// <param name="FlagWhenUnresolved">پرداختی که Pending می‌ماند یک بار به صف بررسی برود (جاب‌ها).</param>
    /// <param name="VerifyWhenInquiryDisabled">
    /// وقتی استعلام خاموش است (N2)، مسیر Verify موجود مستقیم اجرا شود. فقط اقدام ادمین: انسانی که پنل درگاه را دیده
    /// تصمیم گرفته است. جاب‌ها هرگز بدون استعلام Verify نمی‌کنند.
    /// </param>
    /// <param name="AbandonedAfterMinutes">مهلت رهاشدگی؛ فقط برای متن AuditLog.</param>
    private sealed record ReconciliationRules(
        string Source,
        bool AskGateway,
        bool CancelWhenNotPaid,
        bool FlagWhenUnresolved,
        bool VerifyWhenInquiryDisabled,
        int AbandonedAfterMinutes);

    /// <inheritdoc />
    public async Task<PaymentReconciliationDto> VerifyByAuthorityAsync(
        string authority,
        CancellationToken cancellationToken = default)
    {
        // سد دوم پشت اعتبارسنج (422).
        if (string.IsNullOrWhiteSpace(authority))
            throw new UnprocessableEntityException("شناسهٔ پرداخت (Authority) الزامی است.", "VALIDATION_ERROR");

        var payment = await GetByAuthorityAsync(authority.Trim(), cancellationToken);
        var stateBefore = payment.State;

        var result = await ReconcileAsync(
            payment,
            new ReconciliationRules(
                AdminVerifySource,
                AskGateway: true,
                CancelWhenNotPaid: false,
                FlagWhenUnresolved: false,
                VerifyWhenInquiryDisabled: true,
                AbandonedAfterMinutes: 0));

        // اقدام ادمین همیشه ثبت می‌شود، حتی وقتی چیزی عوض نشد.
        await AuditAsync(
            VerifyByAuthorityAction,
            result.Payment.PaymentId,
            $"order={result.Payment.OrderId?.ToString() ?? "none"} | amount={FormatAmount(result.Payment.Amount)} " +
            $"| gateway={result.GatewayStatus} | gatewayRaw={result.GatewayRawStatus ?? "none"} " +
            $"| gatewayError={result.GatewayErrorCode ?? "none"} | outcome={result.Outcome} " +
            $"| paymentState={stateBefore}->{result.Payment.State} | reviewRequired={result.ReviewRequired}",
            CancellationToken.None);
        await _unitOfWork.SaveChangesAsync(CancellationToken.None);

        _logger.LogWarning(
            "Admin {AdminId} reconciled payment {PaymentId} by authority: gateway {GatewayStatus}, outcome {Outcome}",
            _currentUser.TryGetCurrentUserId(), result.Payment.PaymentId, result.GatewayStatus, result.Outcome);

        return result;
    }

    /// <inheritdoc />
    public async Task<PaymentReconciliationDto> ReconcileStalePaymentAsync(
        int paymentId,
        bool askGateway,
        int abandonedAfterMinutes,
        CancellationToken cancellationToken = default)
    {
        var payment = await LoadPaymentForReconciliationAsync(paymentId, cancellationToken)
            ?? throw new NotFoundException("پرداخت یافت نشد.", "PAYMENT_NOT_FOUND");

        return await ReconcileAsync(
            payment,
            new ReconciliationRules(
                ReconciliationSource,
                askGateway,
                CancelWhenNotPaid: true,
                FlagWhenUnresolved: true,
                VerifyWhenInquiryDisabled: false,
                abandonedAfterMinutes));
    }

    /// <inheritdoc />
    public async Task<PaymentReconciliationDto> ReconcileBeforeOrderCancellationAsync(
        int paymentId,
        CancellationToken cancellationToken = default)
    {
        var payment = await LoadPaymentForReconciliationAsync(paymentId, cancellationToken)
            ?? throw new NotFoundException("پرداخت یافت نشد.", "PAYMENT_NOT_FOUND");

        return await ReconcileAsync(
            payment,
            new ReconciliationRules(
                ReconciliationSource,
                AskGateway: true,
                CancelWhenNotPaid: false,
                FlagWhenUnresolved: true,
                VerifyWhenInquiryDisabled: false,
                AbandonedAfterMinutes: 0));
    }

    /// <summary>
    /// هستهٔ تطبیق. عمداً CancellationToken.None: این مسیر ممکن است پول برداشت کند و نباید نیمه‌کاره رها شود.
    /// </summary>
    private async Task<PaymentReconciliationDto> ReconcileAsync(Payment payment, ReconciliationRules rules)
    {
        if (payment.State is PaymentState.Succeeded or PaymentState.RefundPending or PaymentState.Refunded)
            return Reconciled(payment, null, PaymentReconciliationOutcome.NoChange,
                "این پرداخت قبلاً ثبت شده است؛ کاری برای انجام نیست.");

        // پرداختِ بدون Authority هرگز به درگاه نرسیده است؛ چیزی برای پرسیدن نیست.
        var inquiry = rules.AskGateway && !string.IsNullOrWhiteSpace(payment.TransactionId)
            ? await InquireSafelyAsync(payment)
            : null;

        if (payment.State != PaymentState.Pending)
            return await ReconcileClosedPaymentAsync(payment, inquiry, rules);

        var verifyStarted = PaymentLifecycle.IsVerificationUnresolved(payment);

        switch (inquiry?.Status)
        {
            case PaymentInquiryStatus.Verified:
            case PaymentInquiryStatus.PaidNotVerified:
                return await ReconcilePaidPaymentAsync(payment, inquiry, rules, verifyStarted);

            case PaymentInquiryStatus.Unknown when inquiry.IsInquiryDisabled:
                // تصمیم باز N2: استعلام خاموش است. ادمین (که پنل درگاه را دیده) همان مسیر Verify موجود را با همهٔ
                // قواعدش اجرا می‌کند. جاب‌ها «جایگزین امن» را اجرا می‌کنند: نه Verify خودکار، نه لغو بی‌صدا؛ پرداخت
                // Pending می‌ماند و یک بار به صف بررسی می‌رود.
                if (rules.VerifyWhenInquiryDisabled)
                    return await ReconcilePaidPaymentAsync(payment, inquiry, rules, verifyStarted);

                // Batch 43b (صف مالک ۲۰۲۶-۱۱-۱۶): زرین‌پال فقط با Verify خودِ ما پول برداشت می‌کند. پرداخت کهنه‌ای که
                // Verify آن هرگز آغاز نشده نمی‌تواند برداشت شده باشد؛ جاب آن را مثل پیش از Batch 43 لغو می‌کند (پول
                // تأییدنشده را درگاه برمی‌گرداند) و به صف بررسی نمی‌فرستد. فقط Verify آغازشده با نتیجهٔ نامعلوم می‌ماند.
                // Batch 43c: همین قاعده برای هر دو جاب (اقدام ادمین بالاتر برگشته است)؛ جاب سفارش‌های رهاشده
                // (CancelWhenNotPaid=false) هم پرداخت را لغو می‌کند و سپس سفارش را لغو و موجودی را آزاد می‌کند، تا
                // نتیجه به ترتیب اجرای دو جاب وابسته نباشد.
                if (!verifyStarted)
                    return await CancelAbandonedPaymentAsync(payment, inquiry, rules);

                return await LeavePendingAsync(
                    payment,
                    inquiry,
                    rules,
                    UnresolvedVerificationNote(payment),
                    "استعلام از درگاه خاموش است؛ پرداخت نه خودکار تأیید شد و نه لغو. در صف بررسی است تا ادمین آن را با verify-by-authority قطعی کند.");

            case PaymentInquiryStatus.Unknown:
                return await LeavePendingAsync(
                    payment,
                    inquiry,
                    rules,
                    verifyStarted ? UnresolvedVerificationNote(payment) : UnknownInquiryNote(payment),
                    "درگاه پاسخ قطعی نداد؛ پرداخت در انتظار ماند و دوباره استعلام می‌شود.");

            default:
                // NotPaid، یا استعلام انجام نشده (خاموش بودن استعلام یا نبود Authority).
                if (verifyStarted)
                    return await LeavePendingAsync(
                        payment,
                        inquiry,
                        rules,
                        UnresolvedVerificationNote(payment),
                        "تأیید این پرداخت قبلاً آغاز شده و نتیجه‌اش نامعلوم است؛ لغو نشد. تأیید دوباره آن را قطعی می‌کند.");

                if (!rules.CancelWhenNotPaid)
                    return Reconciled(payment, inquiry, PaymentReconciliationOutcome.LeftPending,
                        "درگاه می‌گوید این پرداخت انجام نشده است. پرداخت در انتظار ماند؛ اگر رها شده باشد جاب پرداخت‌های رهاشده آن را لغو می‌کند.");

                return await CancelAbandonedPaymentAsync(payment, inquiry, rules);
        }
    }

    /// <summary>
    /// درگاه می‌گوید خریدار پرداخت کرده است (تأییدنشده یا قبلاً تأییدشده)؛ یا استعلام خاموش است و ادمین خواسته Verify
    /// اجرا شود. در حالت دوم هیچ پیش‌فرضی دربارهٔ پرداخت نیست: مسیر Verify موجود با همهٔ قواعد خودش تصمیم می‌گیرد.
    /// </summary>
    private async Task<PaymentReconciliationDto> ReconcilePaidPaymentAsync(
        Payment payment, PaymentInquiryResult inquiry, ReconciliationRules rules, bool verifyStarted)
    {
        var ct = CancellationToken.None;
        var captured = inquiry.Status == PaymentInquiryStatus.Verified;
        var paidPerGateway = inquiry.Status is PaymentInquiryStatus.Verified or PaymentInquiryStatus.PaidNotVerified;

        var payments = payment.OrderId is null
            ? new List<Payment> { payment }
            : await ListOrderPaymentsAsync(payment.OrderId.Value, ct);
        var order = payment.OrderId is null
            ? null
            : await _unitOfWork.Repository<Order>().FirstOrDefaultAsync(
                new Spec<Order>().Where(o => o.OrderId == payment.OrderId.Value), ct);
        var refusal = order is null ? null : GetPayabilityRefusal(order, payments, payment);

        if (refusal is not null && paidPerGateway && !captured)
        {
            // پول فقط نزد درگاه «پرداخت‌شدهٔ تأییدنشده» است. Verify آن را برای سفارشی برمی‌داشت که انجام نمی‌شود و برگشت
            // دستی می‌خواست؛ بدون Verify، درگاه خودش پول را به خریدار برمی‌گرداند.
            if (verifyStarted)
                return await LeavePendingAsync(
                    payment,
                    inquiry,
                    rules,
                    UnresolvedVerificationNote(payment),
                    "خریدار پرداخت کرده ولی سفارش دیگر قابل پرداخت نیست و تأیید این پرداخت قبلاً آغاز شده است؛ تأیید نشد و لغو هم نشد. درگاه پولِ تأییدنشده را برمی‌گرداند.");

            return await CancelUnverifiablePaidPaymentAsync(payment, inquiry, rules, refusal.Value.Code);
        }

        string? verifyFailure = null;
        var paymentId = payment.PaymentId;
        try
        {
            await VerifyWithGatewayAsync(payment, rules.Source, gatewayReportsCaptured: captured);
        }
        catch (ServiceUnavailableException ex)
        {
            // Verify پاسخ قطعی نداد یا پرداخت دیگری از همین سفارش در حال تأیید است؛ اجرای بعد دوباره تلاش می‌کند.
            verifyFailure = ex.Code;
        }
        catch (ConflictException ex)
        {
            // رقابت: وضعیت پرداخت یا سفارش در این فاصله عوض شده است (مثلاً لغو سفارش).
            verifyFailure = ex.Code;
        }
        catch (BusinessException ex)
        {
            // Verify قطعی رد شد (مثلاً مبلغ نابرابر)؛ پرداخت Failed شده است.
            verifyFailure = ex.Code;
        }

        var current = await LoadPaymentForReconciliationAsync(paymentId, ct) ?? payment;

        switch (current.State)
        {
            case PaymentState.Succeeded:
            case PaymentState.RefundPending:
            case PaymentState.Refunded:
                await CloseSweeperHoldAsync(current, "the gateway confirmed the payment and it was captured");
                return Reconciled(
                    current,
                    inquiry,
                    current.IsReviewOpen ? PaymentReconciliationOutcome.CapturedNeedsReview : PaymentReconciliationOutcome.Captured,
                    current.IsReviewOpen
                        ? "پول نزد درگاه برداشت شده بود و پرداخت موفق ثبت شد، ولی نیاز به بررسی دارد (صف بررسی را ببینید؛ شاید برگشت وجه لازم باشد)."
                        : "خریدار پرداخت کرده بود؛ پرداخت تأیید و سفارش پرداخت‌شده ثبت شد.");

            case PaymentState.Failed when !paidPerGateway:
                // استعلام خاموش بود و درگاه Verify را رد کرد: پرداختی انجام نشده بود؛ چیزی برای بررسی نیست.
                return Reconciled(current, inquiry, PaymentReconciliationOutcome.Failed,
                    $"درگاه تأیید این پرداخت را رد کرد ({verifyFailure ?? "نامعلوم"})؛ پولی برداشته نشده و پرداخت ناموفق ثبت شد.");

            case PaymentState.Failed:
                {
                    var issue = captured
                        ? $"the gateway inquiry reported {inquiry.Status} (money captured) but Verify was rejected ({verifyFailure}); check the gateway panel — the captured money may need a manual refund"
                        : $"the gateway inquiry reported {inquiry.Status} but Verify was rejected ({verifyFailure}); nothing was captured and the gateway returns the unverified payment to the payer";
                    await FlagForReviewAsync(current, ReviewDetails(current, rules.Source, inquiry, issue, refundNeeded: captured));
                    return Reconciled(current, inquiry, PaymentReconciliationOutcome.Failed,
                        "درگاه پرداخت را گزارش کرده بود ولی تأیید آن را رد کرد؛ پرداخت ناموفق ثبت شد و به صف بررسی رفت.");
                }

            case PaymentState.Pending:
                return await LeavePendingAsync(
                    current,
                    inquiry,
                    rules,
                    UnresolvedVerificationNote(current),
                    $"تأیید پرداخت نتیجهٔ قطعی نداشت ({verifyFailure ?? "نامعلوم"})؛ پرداخت در انتظار ماند و دوباره تلاش می‌شود.");

            case PaymentState.Cancelled when verifyFailure is not null:
                {
                    // مسیر Verify پرداخت را بدون تماس با درگاه رد و لغو کرد (سفارش در این فاصله ناپرداختنی شد، یا استعلام
                    // خاموش بود و سفارش از اول قابل پرداخت نبود). اگر درگاه گفته بود خریدار پرداخت کرده، کسی باید برگشت
                    // خودکار پول را تأیید کند.
                    if (paidPerGateway)
                        await FlagForReviewAsync(current, ReviewDetails(
                            current,
                            rules.Source,
                            inquiry,
                            $"the payer paid at the gateway but the payment was cancelled without Verify ({verifyFailure}), so no money was captured. " +
                            "The gateway returns an unverified payment to the payer automatically — confirm in the gateway panel that it was returned",
                            refundNeeded: false));

                    return Reconciled(current, inquiry, PaymentReconciliationOutcome.Cancelled,
                        $"سفارش این پرداخت قابل پرداخت نیست ({verifyFailure})؛ پرداخت بدون تأیید لغو شد و پولی برداشته نشده است. اگر خریدار پرداخت کرده باشد درگاه آن را برمی‌گرداند.");
                }

            default:
                return Reconciled(current, inquiry, PaymentReconciliationOutcome.NoChange,
                    $"وضعیت پرداخت هم‌زمان تغییر کرد ({verifyFailure ?? current.State.ToString()})؛ تأیید انجام نشد.");
        }
    }

    /// <summary>جاب: پرداخت رهاشده‌ای که درگاه می‌گوید پرداخت نشده (یا استعلام خاموش است) لغو می‌شود، مثل قبل.</summary>
    private async Task<PaymentReconciliationDto> CancelAbandonedPaymentAsync(
        Payment payment, PaymentInquiryResult? inquiry, ReconciliationRules rules)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var inquiryDisabled = inquiry?.IsInquiryDisabled == true;

        payment.TransitionTo(PaymentState.Cancelled, "abandoned: no gateway confirmation", now);
        var reviewClosed = ApplySweeperHoldResolution(
            payment,
            now,
            inquiryDisabled
                ? "the gateway inquiry is off and verification never started, so nothing was captured; it was cancelled as abandoned"
                : "the gateway reports the payment as not paid; it was cancelled");
        _unitOfWork.Repository<Payment>().Update(payment);

        await AuditAsync(
            PaymentLifecycle.CancelledAction,
            payment.PaymentId,
            (rules.AbandonedAfterMinutes > 0
                ? $"abandoned after {rules.AbandonedAfterMinutes} minutes"
                : "abandoned with its order (abandoned-order cleanup)") +
            $" | source={rules.Source} | {GatewayText(inquiry)}" +
            (reviewClosed ? " | the open 'waiting for the gateway' review was closed automatically" : string.Empty) +
            (inquiryDisabled
                ? " | gateway inquiry is off; verification never started and the gateway captures only on our Verify, " +
                  "so nothing was captured — the payment is treated as abandoned (the gateway returns any unverified payment)"
                : string.Empty),
            CancellationToken.None);

        if (!await TrySaveReconciliationAsync(payment.PaymentId, rules.Source))
            return await ConcurrentChangeAsync(payment.PaymentId, inquiry);

        return Reconciled(payment, inquiry, PaymentReconciliationOutcome.Cancelled,
            "پرداخت انجام نشده بود و لغو شد.");
    }

    /// <summary>
    /// خریدار پرداخت کرده، Verify نشده و سفارش دیگر قابل پرداخت نیست: Verify صدا زده نمی‌شود، پرداخت لغو و برای بررسی
    /// علامت می‌خورد. پول برداشته نشده است و درگاه آن را به خریدار برمی‌گرداند.
    /// </summary>
    private async Task<PaymentReconciliationDto> CancelUnverifiablePaidPaymentAsync(
        Payment payment, PaymentInquiryResult inquiry, ReconciliationRules rules, string refusalCode)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var reason = $"not verified: {refusalCode} (order {payment.OrderId}); the gateway returns the unverified payment to the payer";

        payment.TransitionTo(PaymentState.Cancelled, reason, now);

        var details = ReviewDetails(
            payment,
            rules.Source,
            inquiry,
            $"the payer paid at the gateway but the order is no longer payable ({refusalCode}); the payment was NOT verified, so no money was captured, " +
            "and it was cancelled. The gateway returns an unverified payment to the payer automatically — confirm in the gateway panel that it was returned",
            refundNeeded: false);
        payment.FlagForReview(now, details);
        _unitOfWork.Repository<Payment>().Update(payment);

        await AuditAsync(
            PaymentLifecycle.NotVerifiedAction,
            payment.PaymentId,
            $"source={rules.Source} | {reason} | paymentState={payment.State} | amount={FormatAmount(payment.Amount)} | {GatewayText(inquiry)}",
            CancellationToken.None);
        await AuditAsync(PaymentLifecycle.ReviewRequiredAction, payment.PaymentId, details, CancellationToken.None);

        if (!await TrySaveReconciliationAsync(payment.PaymentId, rules.Source))
            return await ConcurrentChangeAsync(payment.PaymentId, inquiry);

        _logger.LogError(
            "Payment {PaymentId} was paid at the gateway but order {OrderId} is no longer payable ({Code}); it was cancelled without Verify and flagged for review.",
            payment.PaymentId, payment.OrderId, refusalCode);

        return Reconciled(payment, inquiry, PaymentReconciliationOutcome.Cancelled,
            "خریدار پرداخت کرده بود ولی سفارش دیگر قابل پرداخت نیست؛ پرداخت تأیید نشد و لغو شد. درگاه پولِ تأییدنشده را به خریدار برمی‌گرداند؛ پرداخت در صف بررسی است.");
    }

    /// <summary>
    /// پرداخت Pending می‌ماند. جاب آن را فقط یک بار به صف بررسی می‌فرستد («یک بار» از ستون خودِ پرداخت، Batch 42؛
    /// بررسیِ بسته‌شده دوباره باز نمی‌شود).
    /// </summary>
    private async Task<PaymentReconciliationDto> LeavePendingAsync(
        Payment payment, PaymentInquiryResult? inquiry, ReconciliationRules rules, string note, string message)
    {
        if (rules.FlagWhenUnresolved && payment.ReviewRequiredAtUtc is null)
        {
            _logger.LogError(
                "Payment {PaymentId} is Pending and could not be reconciled ({Gateway}); it was left Pending and flagged for manual review.",
                payment.PaymentId, GatewayText(inquiry));

            payment.FlagForReview(_timeProvider.GetUtcNow().UtcDateTime, note);
            _unitOfWork.Repository<Payment>().Update(payment);
            await AuditAsync(
                PaymentLifecycle.ReviewRequiredAction, payment.PaymentId, $"{note} | {GatewayText(inquiry)}", CancellationToken.None);

            if (!await TrySaveReconciliationAsync(payment.PaymentId, rules.Source))
                return await ConcurrentChangeAsync(payment.PaymentId, inquiry);
        }

        return Reconciled(payment, inquiry, PaymentReconciliationOutcome.LeftPending, message);
    }

    /// <summary>پرداخت بسته (Cancelled/Failed/Initiated): وضعیت عوض نمی‌شود؛ فقط پولِ برداشته‌شدهٔ ثبت‌نشده علامت می‌خورد.</summary>
    private async Task<PaymentReconciliationDto> ReconcileClosedPaymentAsync(
        Payment payment, PaymentInquiryResult? inquiry, ReconciliationRules rules)
    {
        switch (inquiry?.Status)
        {
            case PaymentInquiryStatus.Verified:
                {
                    var issue = $"the gateway reports this authority as verified (money captured) but the payment is {payment.State}; " +
                                "the captured money is not recorded and needs a manual refund";

                    // کلیک دوبارهٔ ادمین همان مشکل را دوباره به شرح اضافه نمی‌کند.
                    if (!(payment.IsReviewOpen && payment.ReviewNote?.Contains(issue, StringComparison.Ordinal) == true))
                        await FlagForReviewAsync(payment, ReviewDetails(payment, rules.Source, inquiry, issue, refundNeeded: true));

                    return Reconciled(payment, inquiry, PaymentReconciliationOutcome.NoChange,
                        $"درگاه می‌گوید پول این پرداخت برداشته شده، ولی پرداخت در وضعیت {payment.State} است و قابل ثبت نیست؛ به صف بررسی رفت و برگشت وجه دستی لازم است.");
                }

            case PaymentInquiryStatus.PaidNotVerified:
                return Reconciled(payment, inquiry, PaymentReconciliationOutcome.NoChange,
                    $"خریدار پرداخت کرده ولی این پرداخت در وضعیت {payment.State} است و تأیید نمی‌شود؛ درگاه پولِ تأییدنشده را به خریدار برمی‌گرداند. برای پرداخت سفارش، پرداخت تازه لازم است.");

            default:
                return Reconciled(payment, inquiry, PaymentReconciliationOutcome.NoChange,
                    $"این پرداخت در وضعیت {payment.State} است؛ کاری برای انجام نیست.");
        }
    }

    /// <summary>علامت بررسی + رکورد حسابرسی، در یک ذخیره. شکست ذخیره لاگ Critical می‌شود و پرتاب نمی‌کند.</summary>
    private async Task FlagForReviewAsync(Payment payment, string details)
    {
        _logger.LogError("Payment {PaymentId} needs manual review: {Details}", payment.PaymentId, details);

        try
        {
            payment.FlagForReview(_timeProvider.GetUtcNow().UtcDateTime, details);
            _unitOfWork.Repository<Payment>().Update(payment);
            await AuditAsync(PaymentLifecycle.ReviewRequiredAction, payment.PaymentId, details, CancellationToken.None);
            await _unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex,
                "Could not flag payment {PaymentId} for review: {Details}", payment.PaymentId, details);
        }
    }

    /// <summary>
    /// اگر بررسیِ بازِ این پرداخت فقط همان علامتِ «منتظر پاسخ درگاه»ِ جاب است (متن دست‌نخورده)، با قطعی شدن وضعیت
    /// خودکار بسته می‌شود تا قطعی درگاه صف بررسی را پر از ردیف‌های حل‌شده نکند. هر شرح دیگری باز می‌ماند.
    /// </summary>
    private bool ApplySweeperHoldResolution(Payment payment, DateTime nowUtc, string resolution)
    {
        if (!payment.IsReviewOpen)
            return false;

        if (payment.ReviewNote != UnknownInquiryNote(payment)
            && payment.ReviewNote != InquiryDisabledNote(payment)
            && payment.ReviewNote != UnresolvedVerificationNote(payment))
            return false;

        payment.ResolveReview(nowUtc, resolvedByUserId: null, $"closed automatically by reconciliation: {resolution}");
        return true;
    }

    private async Task CloseSweeperHoldAsync(Payment payment, string resolution)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        if (!ApplySweeperHoldResolution(payment, now, resolution))
            return;

        try
        {
            _unitOfWork.Repository<Payment>().Update(payment);
            await AuditAsync(
                ReviewResolvedAction,
                payment.PaymentId,
                $"order={payment.OrderId?.ToString() ?? "none"} | amount={FormatAmount(payment.Amount)} | paymentState={payment.State} " +
                $"| closed automatically by reconciliation: {resolution}",
                CancellationToken.None);
            await _unitOfWork.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            // پرداخت ثبت شده است؛ بسته نشدن علامت فقط یک ردیف اضافه در صف بررسی است.
            _logger.LogError(ex, "Could not close the reconciliation review flag of payment {PaymentId}", payment.PaymentId);
        }
    }

    /// <summary>ذخیرهٔ تغییر تطبیق با کنترل RowVersion. تعارض هم‌زمانی ⇒ false و ChangeTracker پاک می‌شود.</summary>
    private async Task<bool> TrySaveReconciliationAsync(int paymentId, string source)
    {
        var ct = CancellationToken.None;

        await _unitOfWork.BeginTransactionAsync(ct);
        try
        {
            await _unitOfWork.SaveChangesAsync(ct);
            await _unitOfWork.CommitTransactionAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // درخواست دیگری (مثلاً Verify خودِ خریدار) هم‌زمان همین پرداخت را تغییر داده است؛ آن برنده است.
            await _unitOfWork.RollbackTransactionAsync(ct);
            _logger.LogWarning(ex,
                "Concurrent change while reconciling payment {PaymentId} via {Source}; nothing was changed.", paymentId, source);
            return false;
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(ct);
            throw;
        }
    }

    private async Task<PaymentReconciliationDto> ConcurrentChangeAsync(int paymentId, PaymentInquiryResult? inquiry)
    {
        var current = await LoadPaymentForReconciliationAsync(paymentId, CancellationToken.None)
            ?? throw new NotFoundException("پرداخت یافت نشد.", "PAYMENT_NOT_FOUND");

        return Reconciled(
            current,
            inquiry,
            current.State == PaymentState.Pending ? PaymentReconciliationOutcome.LeftPending : PaymentReconciliationOutcome.NoChange,
            "پرداخت هم‌زمان توسط درخواست دیگری تغییر کرد؛ این تطبیق چیزی را عوض نکرد.");
    }

    private Task<Payment?> LoadPaymentForReconciliationAsync(int paymentId, CancellationToken cancellationToken)
        => _unitOfWork.Repository<Payment>().FirstOrDefaultAsync(
            new Spec<Payment>().Where(p => p.PaymentId == paymentId).AsTracking(),
            cancellationToken);

    /// <summary>استعلام از درگاه؛ قرارداد می‌گوید پرتاب نمی‌کند، ولی هر خطا اینجا هم «نامعلوم» می‌شود، نه «پرداخت‌نشده».</summary>
    private async Task<PaymentInquiryResult> InquireSafelyAsync(Payment payment)
    {
        try
        {
            return await _gateway.InquireAsync(payment.TransactionId!, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Gateway inquiry threw for payment {PaymentId}; status unknown", payment.PaymentId);
            return PaymentInquiryResult.Unknown("GATEWAY_ERROR", "ارتباط با درگاه برقرار نشد.");
        }
    }

    private PaymentReconciliationDto Reconciled(
        Payment payment, PaymentInquiryResult? inquiry, PaymentReconciliationOutcome outcome, string message) => new()
        {
            Payment = ToDto(payment),
            GatewayStatus = inquiry?.Status.ToString() ?? "NotAsked",
            GatewayRawStatus = inquiry?.GatewayStatus,
            GatewayErrorCode = inquiry?.ErrorCode,
            Outcome = outcome.ToString(),
            ReviewRequired = payment.IsReviewOpen,
            Message = message
        };

    private static string GatewayText(PaymentInquiryResult? inquiry)
        => inquiry is null
            ? "gateway=NotAsked"
            : $"gateway={inquiry.Status} | gatewayRaw={inquiry.GatewayStatus ?? "none"}" +
              (inquiry.ErrorCode is null ? string.Empty : $" | gatewayError={inquiry.ErrorCode}");

    private static string FormatAmount(decimal amount)
        => amount.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static string ReviewDetails(
        Payment payment, string source, PaymentInquiryResult inquiry, string issue, bool refundNeeded)
        => $"source={source} | order={payment.OrderId?.ToString() ?? "none"} | amount={FormatAmount(payment.Amount)} " +
           $"| paymentState={payment.State} | {GatewayText(inquiry)} | issues: {issue}" +
           (refundNeeded ? " | refundNeeded=true" : " | moneyCaptured=false");

    /// <summary>
    /// شرحِ ثابتِ «Verify آغاز شده و نتیجه‌اش نامعلوم است» (همان متن Batch 5/41). عمداً فقط تابع خودِ پرداخت است تا
    /// <see cref="ApplySweeperHoldResolution"/> بتواند علامتِ دست‌نخوردهٔ جاب را بشناسد.
    /// </summary>
    private static string UnresolvedVerificationNote(Payment payment)
        => $"source=abandoned-payment sweep | order={payment.OrderId?.ToString() ?? "none"} | amount={FormatAmount(payment.Amount)} " +
           "| paymentState=Pending | issues: the payment's verification outcome is unknown (verify started, no definitive gateway answer); " +
           "the sweep skipped it — verify the payment again to resolve it";

    /// <summary>شرحِ ثابتِ «درگاه به استعلام پاسخ قطعی نداد».</summary>
    private static string UnknownInquiryNote(Payment payment)
        => $"source=abandoned-payment sweep | order={payment.OrderId?.ToString() ?? "none"} | amount={FormatAmount(payment.Amount)} " +
           "| paymentState=Pending | issues: the gateway inquiry gave no definitive answer for this stale pending payment; " +
           "it was left Pending and is asked again on the next run";

    /// <summary>
    /// شرحِ ثابتِ «استعلام خاموش است» (جایگزین امنِ تصمیم باز N2). از Batch 43c دیگر نوشته نمی‌شود (پرداختِ هرگز
    /// Verify‌نشده لغو می‌شود)؛ فقط برای بستن خودکار علامت‌هایی که نسخه‌های پیشین گذاشته‌اند نگه داشته شده است.
    /// متن را تغییر ندهید، وگرنه آن علامت‌ها دیگر خودکار بسته نمی‌شوند.
    /// </summary>
    private static string InquiryDisabledNote(Payment payment)
        => $"source=abandoned-payment sweep | order={payment.OrderId?.ToString() ?? "none"} | amount={FormatAmount(payment.Amount)} " +
           "| paymentState=Pending | issues: the gateway inquiry is turned off (PaymentGatewaySettings:EnableInquiry=false), so it is not known " +
           "whether this stale pending payment was paid; it was neither verified nor cancelled automatically. Check the gateway panel: " +
           "if it was paid run POST payments/verify-by-authority, otherwise cancel the order";

    private PaymentDto ToDto(Payment payment) => PaymentSupport.ToDto(_mapper, _currentUser, payment);
    private PaymentDto ToOwnerDto(Payment payment) => PaymentSupport.ToOwnerDto(_mapper, _currentUser, payment);
    private Task<List<Payment>> ListOrderPaymentsAsync(int orderId, CancellationToken ct) => PaymentSupport.ListOrderPaymentsAsync(_unitOfWork, orderId, ct);
    private Task AuditAsync(string action, int paymentId, string? details, CancellationToken ct) => PaymentSupport.AuditAsync(_auditService, action, paymentId, details, ct);
    private static (int PageNumber, int PageSize) NormalizePaging(int pageNumber, int pageSize) => PaymentSupport.NormalizePaging(pageNumber, pageSize);
}