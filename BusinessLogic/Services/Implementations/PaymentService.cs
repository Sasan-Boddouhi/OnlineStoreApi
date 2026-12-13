using Application.Entities;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 85 — نمای نازک بر روی <see cref="IPaymentInitiationService"/>،
/// <see cref="IPaymentVerificationService"/> و <see cref="IRefundService"/>.
/// منطق واقعی در سه سرویس تخصصی است.
/// </summary>
public sealed class PaymentService : IPaymentService
{
    public const string AdminRefundRequestedAction = RefundService.AdminRefundRequestedAction;
    public const string ReviewResolvedAction = PaymentVerificationService.ReviewResolvedAction;
    public const string ReconciliationSource = PaymentVerificationService.ReconciliationSource;
    public const string AdminVerifySource = PaymentVerificationService.AdminVerifySource;
    public const string VerifyByAuthorityAction = PaymentVerificationService.VerifyByAuthorityAction;

    private readonly IPaymentInitiationService _initiation;
    private readonly IPaymentVerificationService _verification;
    private readonly IRefundService _refund;

    public PaymentService(
        IPaymentInitiationService initiation,
        IPaymentVerificationService verification,
        IRefundService refund)
    {
        _initiation = initiation;
        _verification = verification;
        _refund = refund;
    }

    public Task<InitiatePaymentResultDto> InitiateAsync(
        int orderId,
        string? idempotencyKey,
        CancellationToken cancellationToken = default,
        string? returnTarget = null)
        => _initiation.InitiateAsync(orderId, idempotencyKey, cancellationToken, returnTarget);

    public Task<PaymentDto> VerifyAsync(string authority, CancellationToken cancellationToken = default)
        => _verification.VerifyAsync(authority, cancellationToken);

    public Task<PaymentDto?> GetByOrderAsync(int orderId, CancellationToken cancellationToken = default)
        => _initiation.GetByOrderAsync(orderId, cancellationToken);

    public Task<PagedResult<PaymentDto>> GetPaymentsAsync(
        PaymentState? state,
        PaymentGatewayType? gateway,
        int? orderId,
        DateTime? fromUtc,
        DateTime? toUtc,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
        => _initiation.GetPaymentsAsync(state, gateway, orderId, fromUtc, toUtc, pageNumber, pageSize, cancellationToken);

    public Task<PaymentDto> RefundPaymentAsync(
        int paymentId,
        string? reason = null,
        CancellationToken cancellationToken = default)
        => _refund.RefundPaymentAsync(paymentId, reason, cancellationToken);

    public Task<PaymentDto> ConfirmRefundAsync(
        int paymentId,
        ConfirmRefundRequest request,
        CancellationToken cancellationToken = default)
        => _refund.ConfirmRefundAsync(paymentId, request, cancellationToken);

    public Task<PagedResult<PaymentDto>> GetRefundQueueAsync(
        int pageNumber,
        int pageSize,
        bool includeRefunded = false,
        CancellationToken cancellationToken = default)
        => _refund.GetRefundQueueAsync(pageNumber, pageSize, includeRefunded, cancellationToken);

    public Task<PagedResult<PaymentReviewDto>> GetReviewQueueAsync(
        int pageNumber,
        int pageSize,
        bool includeResolved = false,
        CancellationToken cancellationToken = default)
        => _verification.GetReviewQueueAsync(pageNumber, pageSize, includeResolved, cancellationToken);

    public Task<PaymentReviewDto> ResolveReviewAsync(
        int paymentId,
        string note,
        CancellationToken cancellationToken = default)
        => _verification.ResolveReviewAsync(paymentId, note, cancellationToken);

    public Task<PaymentReconciliationDto> VerifyByAuthorityAsync(
        string authority,
        CancellationToken cancellationToken = default)
        => _verification.VerifyByAuthorityAsync(authority, cancellationToken);

    public Task<PaymentReconciliationDto> ReconcileStalePaymentAsync(
        int paymentId,
        bool askGateway,
        int abandonedAfterMinutes,
        CancellationToken cancellationToken = default)
        => _verification.ReconcileStalePaymentAsync(paymentId, askGateway, abandonedAfterMinutes, cancellationToken);

    public Task<PaymentReconciliationDto> ReconcileBeforeOrderCancellationAsync(
        int paymentId,
        CancellationToken cancellationToken = default)
        => _verification.ReconcileBeforeOrderCancellationAsync(paymentId, cancellationToken);
}
