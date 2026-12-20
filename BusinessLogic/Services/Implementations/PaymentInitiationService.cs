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
/// Batch 85 — شروع پرداخت و کوئری‌های خواندنی پرداخت (جداشده از <see cref="PaymentService"/>).
/// </summary>
public sealed class PaymentInitiationService : IPaymentInitiationService
{
    private static readonly HashSet<string> GatewayOutageCodes = new(StringComparer.Ordinal)
    {
        "GATEWAY_ERROR", "GATEWAY_UNAVAILABLE", "GATEWAY_TIMEOUT", "GATEWAY_BAD_RESPONSE", "GATEWAY_DISABLED", "GATEWAY_NOT_CONFIGURED"
    };

    private readonly IUnitOfWork _unitOfWork;
    private readonly IMapper _mapper;
    private readonly IPaymentGateway _gateway;
    private readonly ICurrentUserService _currentUser;
    private readonly IAuditService _auditService;
    private readonly TimeProvider _timeProvider;
    private readonly PaymentGatewaySettings _settings;
    private readonly ILogger<PaymentInitiationService> _logger;
    private readonly IReceiptNumberGenerator? _receiptNumberGenerator;

    public PaymentInitiationService(
        IUnitOfWork unitOfWork,
        IMapper mapper,
        IPaymentGateway gateway,
        ICurrentUserService currentUser,
        IAuditService auditService,
        TimeProvider timeProvider,
        IOptions<PaymentGatewaySettings> settings,
        ILogger<PaymentInitiationService> logger,
        IReceiptNumberGenerator? receiptNumberGenerator = null)
    {
        _unitOfWork = unitOfWork;
        _mapper = mapper;
        _gateway = gateway;
        _currentUser = currentUser;
        _auditService = auditService;
        _timeProvider = timeProvider;
        _settings = settings.Value;
        _logger = logger;
        _receiptNumberGenerator = receiptNumberGenerator;
    }

    // ==================== Initiate ====================

    /// <summary>
    /// شروع پرداخت. Batch 5 (F-06):
    ///  • سفارشی که پرداخت موفق دارد → 409 ORDER_ALREADY_PAID؛ سفارش لغوشده/ارسال‌شده/… → 409 ORDER_NOT_PAYABLE.
    ///  • اگر Verify یکی از پرداخت‌های باز سفارش آغاز شده و نتیجه‌اش نامعلوم است → 409 PAYMENT_VERIFICATION_PENDING.
    ///  • پرداخت باز جوان‌تر از <see cref="PaymentGatewaySettings.OpenPaymentReuseMinutes"/> با همان مبلغ دوباره
    ///    برگردانده می‌شود (isReplay=true، همان Authority)؛ پرداخت باز قدیمی‌تر لغو و پرداخت تازه ساخته می‌شود.
    ///  • مبلغ، ریال صحیح است: مبلغ ذخیره‌شده روی Payment دقیقاً همانی است که به درگاه فرستاده و در Verify تکرار می‌شود.
    /// </summary>
    public async Task<InitiatePaymentResultDto> InitiateAsync(
        int orderId,
        string? idempotencyKey,
        CancellationToken cancellationToken = default,
        string? returnTarget = null)
    {
        var key = NormalizeKey(idempotencyKey);

        // ---- Idempotency + ownership, قبل از هر اثر جانبی ----
        var spec = new Spec<Order>().Where(o => o.OrderId == orderId).Include(o => o.OrderItems).AsTracking();
        var order = await _unitOfWork.Repository<Order>().FirstOrDefaultAsync(spec, cancellationToken);

        if (order is null)
            throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        await EnsureOrderBelongsToCurrentUserAsync(order, cancellationToken);

        if (key is not null)
        {
            // Batch 63: کلید در محدودهٔ همین سفارش جست‌وجو می‌شود؛ همان کلید روی سفارش دیگری ردیف تازه می‌سازد.
            var existing = await FindByKeyAsync(key, orderId, cancellationToken);

            if (existing is not null)
            {
                _logger.LogInformation(
                    "Idempotent replay for key {Key} of order {OrderId}, payment {PaymentId}",
                    key, orderId, existing.PaymentId);

                return ToReplayResult(existing, orderId);
            }
        }

        var payments = await ListOrderPaymentsAsync(orderId, cancellationToken);
        var refusal = GetPayabilityRefusal(order, payments, payment: null);
        if (refusal is not null)
            throw new ConflictException(refusal.Value.Message, refusal.Value.Code);

        var amount = EnsureWholeRial(order.GatewayPayableAmount, orderId);

        if (amount <= 0)
            throw new BusinessException("مبلغ سفارش نامعتبر است.", "INVALID_PAYMENT_AMOUNT");

        var openPayments = payments.Where(PaymentLifecycle.IsOpen).ToList();
        if (openPayments.Count > 0)
        {
            var unresolved = PaymentLifecycle.FindUnresolvedVerifications(openPayments);
            if (unresolved.Count > 0)
                throw new ConflictException(
                    "تأیید پرداخت قبلی این سفارش هنوز نتیجهٔ قطعی ندارد؛ ابتدا همان پرداخت را دوباره تأیید کنید.",
                    "PAYMENT_VERIFICATION_PENDING");

            var reusable = FindReusableOpenPayment(openPayments, amount);
            if (reusable is not null)
            {
                _logger.LogInformation(
                    "Initiate for order {OrderId} returns open payment {PaymentId} instead of creating a second one",
                    orderId, reusable.PaymentId);
                return ToReplayResult(reusable, orderId);
            }
        }

        // ---- فراخوانی درگاه (ابتدا درگاه صدا زده می‌شود تا در صورت شکست فاکتور بی‌مصرف ساخته نشود) ----
        var initiation = await _gateway.InitiateAsync(
            new PaymentInitiationRequest(orderId, amount, ResolveCallbackUrl(returnTarget), $"Order {orderId}"),
            cancellationToken);

        if (!initiation.Success)
        {
            _logger.LogWarning(
                "Gateway initiation failed for order {OrderId}: {Code}", orderId, initiation.ErrorCode);

            // هیچ رکورد Pending ساخته نمی‌شود: پرداختی که هرگز شروع نشده، نباید وجود داشته باشد.
            // Batch 54 (API-06): قطع یا ناپایداری درگاه 503 با Retry-After است؛ مبلغ نامعتبر 422؛ ردّ صریح درگاه همان 400 می‌ماند.
            var failureCode = initiation.ErrorCode ?? "PAYMENT_INITIATION_FAILED";
            var failureMessage = initiation.ErrorMessage ?? "شروع پرداخت ناموفق بود.";
            if (GatewayOutageCodes.Contains(failureCode))
                throw new ServiceUnavailableException(failureMessage, failureCode, _settings.VerifyRetryAfterSeconds);
            if (failureCode == "INVALID_AMOUNT")
                throw new UnprocessableEntityException(failureMessage, failureCode);
            throw new BusinessException(failureMessage, failureCode);
        }

        await _unitOfWork.BeginTransactionAsync(cancellationToken);
        Payment payment;
        try
        {
            var invoice = await EnsureInvoiceAsync(order, cancellationToken);

            var now = _timeProvider.GetUtcNow().UtcDateTime;

            // Batch 5 (F-06): در هر لحظه حداکثر یک پرداخت باز برای سفارش؛ پرداخت باز قدیمی دیگر Verify نمی‌شود.
            await PaymentLifecycle.CancelOpenPaymentsAsync(
                _unitOfWork, _auditService, openPayments, "superseded by a new payment initiation", now, cancellationToken);

            payment = new Payment
            {
                Amount = amount,
                OrderId = orderId,
                InvoiceId = invoice.InvoiceId,
                Gateway = ResolveGatewayType(),
                IdempotencyKey = key,
                State = PaymentState.Initiated,
                PaymentDate = now,
                LastStateChangedAtUtc = now
            };

            // پرداخت فقط بعد از دریافت Authority معتبر Pending می‌شود.
            payment.TransactionId = initiation.Authority;
            payment.TransitionTo(PaymentState.Pending, now);

            await _unitOfWork.Repository<Payment>().AddAsync(payment, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            // ثبت شروع پرداخت در AuditLog (بعد از دریافت شناسه از دیتابیس).
            await AuditAsync(
                "Payment.Initiated", payment.PaymentId, $"order={orderId} | amount={amount} IRR", cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            await _unitOfWork.CommitTransactionAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (key is not null && ex is not DbUpdateConcurrencyException)
        {
            await _unitOfWork.RollbackTransactionAsync(cancellationToken);
            _logger.LogWarning(ex, "Concurrent payment insert for key {Key} of order {OrderId}; returning existing", key, orderId);

            var winner = await FindByKeyAsync(key, orderId, cancellationToken);

            if (winner is null)
                throw;

            return ToReplayResult(winner, orderId);
        }
        catch
        {
            await _unitOfWork.RollbackTransactionAsync(CancellationToken.None);
            throw;
        }

        return new InitiatePaymentResultDto
        {
            PaymentId = payment.PaymentId,
            OrderId = orderId,
            Amount = amount,
            State = payment.State,
            Authority = payment.TransactionId,
            RedirectUrl = initiation.RedirectUrl,
            IsReplay = false
        };
    }

    private InitiatePaymentResultDto ToReplayResult(Payment existing, int orderId) => new()
    {
        PaymentId = existing.PaymentId,
        OrderId = existing.OrderId ?? orderId,
        Amount = existing.Amount,
        State = existing.State,
        Authority = existing.TransactionId,
        // Batch 5 (F-28): آدرس صفحهٔ پرداخت فقط از درگاه ساخته می‌شود (همان آدرس شروع اول، سندباکس‌آگاه).
        RedirectUrl = existing.TransactionId is null ? null : _gateway.BuildRedirectUrl(existing.TransactionId),
        IsReplay = true
    };

    private Payment? FindReusableOpenPayment(IEnumerable<Payment> openPayments, decimal amount)
    {
        if (_settings.OpenPaymentReuseMinutes <= 0)
            return null;

        var cutoff = _timeProvider.GetUtcNow().UtcDateTime.AddMinutes(-_settings.OpenPaymentReuseMinutes);

        return openPayments
            .Where(p => p.State == PaymentState.Pending
                        && p.TransactionId is not null
                        && p.Amount == amount
                        && p.LastStateChangedAtUtc >= cutoff)
            .OrderByDescending(p => p.PaymentId)
            .FirstOrDefault();
    }

    /// <summary>
    /// Batch 45 (FIN-06): همهٔ مبالغ سفارش در PricingService ریال کامل‌اند، پس جمع سفارش هرگز کسر ریال ندارد.
    /// اگر داشته باشد (دادهٔ خراب یا سفارش پیش از Batch 45) پرداخت شروع نمی‌شود؛ پیش‌تر کسر بی‌صدا حذف می‌شد
    /// (کف) و مبلغ دریافتی تا ۰٫۹۹ ریال از جمع سفارش کمتر بود.
    /// </summary>
    private decimal EnsureWholeRial(decimal orderTotal, int orderId)
    {
        if (!RialMoney.IsWhole(orderTotal))
        {
            _logger.LogError(
                "Order {OrderId} total {Total} has a fraction of a rial; payment refused (pricing invariant)",
                orderId, orderTotal);
            throw new BusinessRuleViolationException(
                "مبلغ این سفارش ریال کامل نیست و قابل پرداخت نیست؛ با پشتیبانی تماس بگیرید.", RialMoney.NotWholeErrorCode);
        }

        return orderTotal;
    }

    /// <summary>
    /// پرداخت سفارش: پرداخت موفق اگر هست، وگرنه آخرین پرداخت. (Batch 5: با لغو پرداخت‌های جایگزین‌شده، یک سفارش
    /// چند پرداخت دارد و قدیمی‌ترین دیگر نمایندهٔ وضعیت نیست.)
    /// </summary>
    public async Task<PaymentDto?> GetByOrderAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var order = await _unitOfWork.Repository<Order>().GetByIdAsync(orderId, cancellationToken);
        if (order is null)
            return null;

        await EnsureOrderBelongsToCurrentUserAsync(order, cancellationToken);

        var payments = await _unitOfWork.Repository<Payment>()
            .ListAsync(new Spec<Payment>().Where(p => p.OrderId == orderId), cancellationToken);

        var payment = payments.FirstOrDefault(p => p.State == PaymentState.Succeeded)
                      ?? payments.OrderByDescending(p => p.PaymentId).FirstOrDefault();

        // مالکیت سفارش بالاتر ثابت شده است (یا فراخوان ادمین است)؛ صاحب سفارش کارت ماسک‌شدهٔ خودش را می‌بیند.
        return payment is null ? null : ToOwnerDto(payment);
    }

    /// <inheritdoc />
    public async Task<BusinessLogic.DTOs.Shared.PagedResult<PaymentDto>> GetPaymentsAsync(
        PaymentState? state,
        PaymentGatewayType? gateway,
        int? orderId,
        DateTime? fromUtc,
        DateTime? toUtc,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        (pageNumber, pageSize) = NormalizePaging(pageNumber, pageSize);

        var from = fromUtc?.ToUniversalTime();
        var to = toUtc?.ToUniversalTime();
        if (from.HasValue && to.HasValue && from.Value > to.Value)
            throw new UnprocessableEntityException("بازهٔ تاریخ نامعتبر است؛ ابتدا باید پیش از پایان باشد.", "VALIDATION_ERROR");

        var spec = new Spec<Payment>();
        if (state.HasValue)
            spec.Where(p => p.State == state.Value);
        if (gateway.HasValue)
            spec.Where(p => p.Gateway == gateway.Value);
        if (orderId.HasValue)
            spec.Where(p => p.OrderId == orderId.Value);
        if (from.HasValue)
            spec.Where(p => p.PaymentDate >= from.Value);
        if (to.HasValue)
            spec.Where(p => p.PaymentDate <= to.Value);

        spec.OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.PaymentId);

        var repository = _unitOfWork.Repository<Payment>();
        var total = await repository.CountAsync(spec, cancellationToken);
        var items = await repository.ListAsync(
            spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

        return new BusinessLogic.DTOs.Shared.PagedResult<PaymentDto>
        {
            Items = items.Select(ToDto).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    /// <summary>Batch 63: IdempotencyKey فقط در محدودهٔ سفارش یکتاست، پس جست‌وجو هم با OrderId انجام می‌شود.</summary>
    private async Task<Payment?> FindByKeyAsync(string key, int orderId, CancellationToken cancellationToken)
        => await _unitOfWork.Repository<Payment>()
            .FirstOrDefaultAsync(
                new Spec<Payment>().Where(p => p.OrderId == orderId && p.IdempotencyKey == key),
                cancellationToken);

    /// <summary>
    /// مالکیت سفارش. ادمین اجازهٔ دیدن دارد؛ بقیه فقط سفارش خودشان.
    /// </summary>
    private async Task EnsureOrderBelongsToCurrentUserAsync(Order order, CancellationToken cancellationToken)
    {
        // Batch 57 (F-21): خواندن سفارش با مجوز finance.read (مدیر مالی) یا مالکیت.
        if (await _currentUser.HasPermissionAsync(PermissionCodes.FinanceRead, cancellationToken))
            return;

        var userId = _currentUser.TryGetCurrentUserId();
        if (userId is null)
            throw new ForbiddenException("دسترسی به این سفارش مجاز نیست.", "PAYMENT_FORBIDDEN");

        // Order.CustomerId → Customer.UserId
        var customer = await _unitOfWork.Repository<Customer>()
            .FirstOrDefaultAsync(new Spec<Customer>().Where(c => c.CustomerId == order.CustomerId), cancellationToken);

        if (customer is null || customer.UserId != userId.Value)
            throw new ForbiddenException("این سفارش متعلق به کاربر دیگری است.", "PAYMENT_FORBIDDEN");
    }

    /// <summary>
    /// Batch 63: کلید می‌تواند از هدر <c>Idempotency-Key</c> بیاید و از اعتبارسنج بدنه عبور نکند؛
    /// طول ستون Payment.IdempotencyKey سقف دارد، پس همین‌جا هم سنجیده می‌شود.
    /// </summary>
    private static string? NormalizeKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
            return null;

        var trimmed = key.Trim();
        if (trimmed.Length > 64)
            throw new UnprocessableEntityException("کلید یکتایی نباید بیش از ۶۴ کاراکتر باشد.", "VALIDATION_ERROR");

        return trimmed;
    }

    private PaymentGatewayType ResolveGatewayType()
        => Enum.TryParse<PaymentGatewayType>(_settings.Provider, ignoreCase: true, out var parsed)
            ? parsed
            : PaymentGatewayType.Manual;

    /// <summary>
    /// Batch 56 (N17): آدرس بازگشت فقط از تنظیمات و فقط برای نوع‌های شناخته‌شده انتخاب می‌شود.
    /// کلاینت هرگز آدرس دلخواه نمی‌فرستد (بدون open-redirect). نوع ناشناخته یا نوع بدون آدرس → 422.
    /// </summary>
    private string ResolveCallbackUrl(string? returnTarget)
    {
        if (string.IsNullOrWhiteSpace(returnTarget))
            return _settings.CallbackUrl;

        var target = returnTarget.Trim();
        var supported = target is "web" or "android" or "ios"
                        || target.Equals("web", StringComparison.OrdinalIgnoreCase)
                        || target.Equals("android", StringComparison.OrdinalIgnoreCase)
                        || target.Equals("ios", StringComparison.OrdinalIgnoreCase);
        if (!supported)
            throw new UnprocessableEntityException("نوع کلاینت بازگشت باید web، android یا ios باشد.", "INVALID_RETURN_TARGET");

        if (_settings.ReturnTargets.TryGetValue(target, out var configured) && !string.IsNullOrWhiteSpace(configured))
            return configured;

        if (target.Equals("web", StringComparison.OrdinalIgnoreCase))
            return _settings.CallbackUrl;

        throw new UnprocessableEntityException(
            $"برای کلاینت «{target}» آدرس بازگشت تنظیم نشده است.", "INVALID_RETURN_TARGET");
    }

    private PaymentDto ToDto(Payment payment) => PaymentSupport.ToDto(_mapper, _currentUser, payment);
    private PaymentDto ToOwnerDto(Payment payment) => PaymentSupport.ToOwnerDto(_mapper, _currentUser, payment);
    private Task<List<Payment>> ListOrderPaymentsAsync(int orderId, CancellationToken ct) => PaymentSupport.ListOrderPaymentsAsync(_unitOfWork, orderId, ct);
    private Task AuditAsync(string action, int paymentId, string? details, CancellationToken ct) => PaymentSupport.AuditAsync(_auditService, action, paymentId, details, ct);
    private static (int PageNumber, int PageSize) NormalizePaging(int pageNumber, int pageSize) => PaymentSupport.NormalizePaging(pageNumber, pageSize);
    private static (string Code, string Message)? GetPayabilityRefusal(Order order, IReadOnlyList<Payment> payments, Payment? payment) => PaymentSupport.GetPayabilityRefusal(order, payments, payment);
    private Task<Invoice> EnsureInvoiceAsync(Order order, CancellationToken ct) => PaymentSupport.EnsureInvoiceAsync(_unitOfWork, _receiptNumberGenerator, _timeProvider, order, ct);
}