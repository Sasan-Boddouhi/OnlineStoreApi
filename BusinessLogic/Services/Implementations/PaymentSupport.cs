using Application.Common.Constants;
using Application.Common.Specifications;
using Application.Entities;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.Payment;
using BusinessLogic.Services.Interfaces;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// ابزارهای مشترک نگاشت، صفحه‌بندی و حسابرسی برای سرویس‌های پرداخت و برگشت وجه (Batch 85).
/// </summary>
internal static class PaymentSupport
{
    public const int MaxQueuePageSize = 100;

    public static (int PageNumber, int PageSize) NormalizePaging(int pageNumber, int pageSize)
        => (Math.Max(1, pageNumber), Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, MaxQueuePageSize));

    public static bool IsAdminCaller(ICurrentUserService currentUser)
        => currentUser.HasPermission(PermissionCodes.FinanceRead);

    public static PaymentDto ToDto(IMapper mapper, ICurrentUserService currentUser, Payment payment)
    {
        var dto = mapper.Map<PaymentDto>(payment);

        if (!IsAdminCaller(currentUser))
        {
            dto.GatewayFee = null;
            dto.GatewayFeeType = null;
            dto.CardPanMasked = null;
        }

        return dto;
    }

    public static PaymentDto ToOwnerDto(IMapper mapper, ICurrentUserService currentUser, Payment payment)
    {
        var dto = ToDto(mapper, currentUser, payment);
        dto.CardPanMasked = payment.CardPanMasked;
        return dto;
    }

    public static async Task<List<Payment>> ListOrderPaymentsAsync(
        IUnitOfWork unitOfWork,
        int orderId,
        CancellationToken cancellationToken)
        => (await unitOfWork.Repository<Payment>().ListAsync(
                new Spec<Payment>().Where(p => p.OrderId == orderId).AsTracking(),
                cancellationToken))
            .ToList();

    public static Task AuditAsync(
        IAuditService auditService,
        string action,
        int paymentId,
        string? details,
        CancellationToken cancellationToken)
        => auditService.RecordAsync(action, nameof(Payment), paymentId.ToString(), details, cancellationToken);

    public static (string Code, string Message)? GetPayabilityRefusal(
        Order order,
        IReadOnlyList<Payment> payments,
        Payment? payment)
    {
        var paid = payments.FirstOrDefault(p => p.State == PaymentState.Succeeded
                                                && (payment is null || p.PaymentId != payment.PaymentId));
        if (paid is not null)
            return ("ORDER_ALREADY_PAID", "این سفارش قبلاً پرداخت شده است.");

        if (order.PaidAtUtc.HasValue && order.WalletAmountUsed >= order.TotalAmount && order.TotalAmount > 0m)
            return ("ORDER_ALREADY_PAID", "این سفارش به‌طور کامل از اعتبار کیف پول پرداخت شده است.");

        if (order.PaidAtUtc.HasValue && order.PaymentMethod == OrderPaymentMethod.BankTransfer)
            return ("ORDER_ALREADY_PAID", "واریز کارت‌به‌کارت این سفارش قبلاً تأیید شده است.");

        if (order.PaymentMethod == OrderPaymentMethod.BankTransfer)
            return ("ORDER_NOT_PAYABLE", "روش پرداخت این سفارش کارت‌به‌کارت است و نیاز به درگاه آنلاین ندارد.");

        if (order.PaymentMethod == OrderPaymentMethod.CashOnDelivery)
            return ("ORDER_NOT_PAYABLE", "روش پرداخت این سفارش پرداخت در محل است و نیاز به درگاه آنلاین ندارد.");

        if (order.Status is not (OrderStatus.Pending or OrderStatus.Processing))
            return ("ORDER_NOT_PAYABLE", "این سفارش در وضعیتی نیست که بتوان برایش پرداخت کرد.");

        return null;
    }

    public static async Task<Invoice> EnsureInvoiceAsync(
        IUnitOfWork unitOfWork,
        IReceiptNumberGenerator? receiptNumberGenerator,
        TimeProvider timeProvider,
        Order order,
        CancellationToken cancellationToken,
        bool saveChanges = true)
    {
        var invoice = await unitOfWork.Repository<Invoice>()
            .FirstOrDefaultAsync(
                new Spec<Invoice>().Where(i => i.OrderId == order.OrderId).AsTracking(),
                cancellationToken);

        if (invoice is not null)
            return invoice;

        long sequenceNumber;
        if (receiptNumberGenerator is not null)
            (sequenceNumber, _) = await receiptNumberGenerator.NextAsync(cancellationToken);
        else
            sequenceNumber = order.OrderId;

        invoice = Invoice.CreateReceipt(order, sequenceNumber, timeProvider.GetUtcNow().UtcDateTime);

        await unitOfWork.Repository<Invoice>().AddAsync(invoice, cancellationToken);
        if (saveChanges)
            await unitOfWork.SaveChangesAsync(cancellationToken);

        return invoice;
    }
}