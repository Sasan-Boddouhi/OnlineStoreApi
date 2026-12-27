using Application.Common.Specifications;
using Application.Entities;
using Application.Interfaces;
using Application.Options;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// M7.9 / ARC-09 — پاک‌سازی سفارش‌های Pending رهاشده پس از انقضای مهلت پرداخت.
///
/// هر سفارش در scope و <c>SaveChangesAsync</c> جداگانه پردازش می‌شود (F-18) تا خطای یک سفارش
/// (مثلاً گروه تحویل‌شده در سفارش Pending) مانع لغو و آزادسازی موجودی بقیه نشود.
/// </summary>
public sealed class AbandonedOrderSweeper : IAbandonedOrderSweeper
{
    private const string ReviewRequiredAction = "Payment.ReviewRequired";

    /// <summary>سفارش Pending پس از این مدت (از <c>OrderDate</c>) رهاشده تلقی و لغو می‌شود.</summary>
    public static readonly TimeSpan OrderTimeout = TimeSpan.FromMinutes(60);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<AbandonedOrderSweeper> _logger;

    public AbandonedOrderSweeper(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        ILogger<AbandonedOrderSweeper> logger)
    {
        _scopeFactory = scopeFactory;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public Task<int> SweepAsync(CancellationToken cancellationToken = default)
        => SweepAsync(_timeProvider.GetUtcNow().UtcDateTime, cancellationToken);

    public async Task<int> SweepAsync(DateTime utcNow, CancellationToken cancellationToken = default)
    {
        var staleOrderIds = await ListStaleOrderIdsAsync(utcNow, cancellationToken);
        if (staleOrderIds.Count == 0)
            return 0;

        _logger.LogInformation("Found {Count} abandoned pending orders to cancel.", staleOrderIds.Count);

        var cancelled = 0;
        var failed = 0;

        foreach (var orderId in staleOrderIds)
        {
            try
            {
                if (await CancelAbandonedOrderAsync(orderId, utcNow, cancellationToken))
                    cancelled++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                failed++;
                _logger.LogError(
                    ex,
                    "AbandonedOrderSweeper could not cancel order {OrderId}; skipped so remaining orders continue.",
                    orderId);
            }
        }

        _logger.LogWarning(
            "AbandonedOrderSweeper cancelled {Cancelled} abandoned orders and released inventory; {Failed} failed.",
            cancelled,
            failed);

        return cancelled;
    }

    private async Task<List<int>> ListStaleOrderIdsAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = _scopeFactory.CreateAsyncScope();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var cutoff = utcNow.Subtract(OrderTimeout);

            return (await unitOfWork.Repository<Order>()
                    .ListAsync(
                        new Spec<Order>().Where(o =>
                            o.Status == OrderStatus.Pending
                            && o.OrderDate < cutoff
                            && !(o.PaymentMethod == OrderPaymentMethod.BankTransfer && o.BankTransferSubmittedAtUtc != null)),
                        cancellationToken))
                .Select(o => o.OrderId)
                .ToList();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new List<int>();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AbandonedOrderSweeper could not list abandoned orders.");
            return new List<int>();
        }
    }

    private async Task<bool> CancelAbandonedOrderAsync(
        int orderId,
        DateTime utcNow,
        CancellationToken cancellationToken)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var order = await unitOfWork.Repository<Order>()
            .FirstOrDefaultAsync(
                new Spec<Order>()
                    .Where(o => o.OrderId == orderId)
                    .Include(o => o.OrderItems)
                    .Include(o => o.SellerGroups)
                    .Include(o => o.Payments)
                    .AsTracking(),
                cancellationToken);

        if (order is null || order.Status != OrderStatus.Pending)
            return false;

        // Phase 17 (Batch 114): سفارش کارت‌به‌کارت که مشتری فیش آن را ثبت کرده تا بررسی ادمین نباید لغو شود.
        if (order.PaymentMethod == OrderPaymentMethod.BankTransfer && order.BankTransferSubmittedAtUtc.HasValue)
            return false;

        var auditService = scope.ServiceProvider.GetRequiredService<IAuditService>();

        // Batch 4c: سفارش با پرداخت Succeeded هرگز لغو نمی‌شود؛ فقط برای بررسی دستی علامت می‌خورد.
        var succeededPayment = order.Payments.FirstOrDefault(p => p.State == PaymentState.Succeeded);
        if (succeededPayment is not null)
        {
            await FlagForReviewOnceAsync(
                unitOfWork,
                auditService,
                order,
                succeededPayment,
                utcNow,
                "order is still Pending although the payment Succeeded; cleanup skipped it",
                cancellationToken);
            return false;
        }

        // Batch 5 / 41: Verify آغازشده با نتیجهٔ نامعلوم لغو نمی‌شود؛ فقط یک بار برای بررسی ثبت می‌شود.
        var unresolved = PaymentLifecycle.FindUnresolvedVerifications(order.Payments);
        if (unresolved.Count > 0)
        {
            foreach (var payment in order.Payments.Where(p => unresolved.Contains(p.PaymentId)))
            {
                await FlagForReviewOnceAsync(
                    unitOfWork,
                    auditService,
                    order,
                    payment,
                    utcNow,
                    "the payment's verification outcome is unknown (verify started, no definitive gateway answer); cleanup skipped the order — verify the payment again to resolve it",
                    cancellationToken);
            }

            return false;
        }

        // Batch 43 / 43c: پیش از لغو سفارش، وضعیت پرداخت‌های باز با درگاه بررسی می‌شود.
        if (!await OpenPaymentsAreUnpaidAsync(scope.ServiceProvider, order, cancellationToken))
            return false;

        // Batch 41 (FIN-01): لغو و آزادسازی از مسیر مشترک IOrderReversalService.
        await scope.ServiceProvider.GetRequiredService<IOrderReversalService>().ReverseAsync(
            order,
            OrderReversalKind.AbandonedOrder,
            "abandoned: order cancelled by timeout",
            cancellationToken);

        unitOfWork.Repository<Order>().Update(order);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return true;
    }

    private async Task<bool> OpenPaymentsAreUnpaidAsync(
        IServiceProvider services,
        Order order,
        CancellationToken cancellationToken)
    {
        var openPaymentIds = order.Payments
            .Where(p => p.State == PaymentState.Pending && !string.IsNullOrWhiteSpace(p.TransactionId))
            .Select(p => p.PaymentId)
            .ToList();

        if (openPaymentIds.Count == 0
            || !services.GetRequiredService<IOptions<AbandonedPaymentSettings>>().Value.InquireGatewayBeforeCancel)
            return true;

        var paymentService = services.GetRequiredService<IPaymentVerificationService>();
        var allUnpaid = true;

        foreach (var paymentId in openPaymentIds)
        {
            var verifyStarted = order.Payments.First(p => p.PaymentId == paymentId).VerifyStartedAtUtc is not null;
            var result = await paymentService.ReconcileBeforeOrderCancellationAsync(paymentId, cancellationToken);

            var neverVerifiedWithInquiryOff =
                result.GatewayErrorCode == PaymentInquiryResult.InquiryDisabledCode
                && result.Outcome == nameof(PaymentReconciliationOutcome.Cancelled)
                && !verifyStarted;

            var unpaid = neverVerifiedWithInquiryOff
                         || (result.GatewayStatus == nameof(PaymentInquiryStatus.NotPaid)
                             && result.Outcome == nameof(PaymentReconciliationOutcome.LeftPending));
            if (unpaid)
                continue;

            allUnpaid = false;
            _logger.LogWarning(
                "Abandoned order {OrderId} was not cancelled: payment {PaymentId} reconciled as {Outcome} (gateway {GatewayStatus}).",
                order.OrderId,
                paymentId,
                result.Outcome,
                result.GatewayStatus);
        }

        return allUnpaid;
    }

    private async Task FlagForReviewOnceAsync(
        IUnitOfWork unitOfWork,
        IAuditService auditService,
        Order order,
        Payment payment,
        DateTime utcNow,
        string issue,
        CancellationToken cancellationToken)
    {
        _logger.LogError(
            "Abandoned-order cleanup skipped order {OrderId} (payment {PaymentId}): {Issue}. Needs manual review.",
            order.OrderId,
            payment.PaymentId,
            issue);

        if (payment.ReviewRequiredAtUtc is not null)
            return;

        var details =
            $"source=abandoned-order cleanup | order={order.OrderId} | amount={payment.Amount} " +
            $"| paymentState={payment.State} | issues: {issue}";

        payment.FlagForReview(utcNow, details);
        unitOfWork.Repository<Payment>().Update(payment);

        await auditService.RecordAsync(
            ReviewRequiredAction,
            nameof(Payment),
            payment.PaymentId.ToString(),
            details,
            cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);
    }
}