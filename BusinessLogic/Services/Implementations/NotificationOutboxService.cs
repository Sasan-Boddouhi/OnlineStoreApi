using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Interfaces;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 92 (FP 38) — نوشتن اعلان‌ها در جدول <see cref="OutboxMessage"/> داخل همان تراکنش عملیات تجاری.
/// هرگز <c>SaveChangesAsync</c> را مستقل صدا نمی‌زند تا پیام فقط در صورت commit تراکنش اصلی ثبت شود.
/// </summary>
public sealed class NotificationOutboxService : INotificationOutboxService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;

    public NotificationOutboxService(IUnitOfWork unitOfWork, TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task EnqueueOrderPaidAsync(Order order, decimal paidAmount, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);

        var phone = await ResolveOrderPhoneAsync(order, cancellationToken);
        if (phone is null)
            return;

        var payload = JsonSerializer.Serialize(new
        {
            orderId = order.OrderId,
            orderNumber = order.OrderNumber,
            amount = paidAmount
        });

        await AddIfNotDuplicateAsync(
            OutboxEventTypes.OrderPaid,
            phone,
            payload,
            $"order-paid:{order.OrderId}",
            cancellationToken);
    }

    public async Task EnqueueOrderShippedAsync(Order order, OrderSellerGroup group, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(group);

        var phone = await ResolveOrderPhoneAsync(order, cancellationToken);
        if (phone is null)
            return;

        var payload = JsonSerializer.Serialize(new
        {
            orderId = order.OrderId,
            orderNumber = order.OrderNumber,
            groupId = group.OrderSellerGroupId,
            carrierName = group.CarrierName ?? string.Empty,
            trackingNumber = group.TrackingNumber ?? string.Empty
        });

        await AddIfNotDuplicateAsync(
            OutboxEventTypes.OrderShipped,
            phone,
            payload,
            $"order-shipped:{group.OrderSellerGroupId}",
            cancellationToken);
    }

    public async Task EnqueuePaymentRefundConfirmedAsync(Payment payment, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payment);

        string? phone = null;
        string? orderNumber = null;

        if (payment.OrderId.HasValue)
        {
            var order = await _unitOfWork.Repository<Order>()
                .FirstOrDefaultAsync(
                    new Spec<Order>().Where(o => o.OrderId == payment.OrderId.Value),
                    cancellationToken);

            if (order is not null)
            {
                orderNumber = order.OrderNumber;
                phone = await ResolveOrderPhoneAsync(order, cancellationToken);
            }
        }

        if (phone is null)
            return;

        var payload = JsonSerializer.Serialize(new
        {
            paymentId = payment.PaymentId,
            orderId = payment.OrderId,
            orderNumber = orderNumber ?? string.Empty,
            amount = payment.Amount,
            bankReference = payment.RefundReference ?? string.Empty
        });

        await AddIfNotDuplicateAsync(
            OutboxEventTypes.RefundConfirmed,
            phone,
            payload,
            $"refund-confirmed:payment:{payment.PaymentId}",
            cancellationToken);
    }

    public async Task EnqueueReturnRefundConfirmedAsync(ReturnRequest returnRequest, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(returnRequest);

        var order = await _unitOfWork.Repository<Order>()
            .FirstOrDefaultAsync(
                new Spec<Order>().Where(o => o.OrderId == returnRequest.OrderId),
                cancellationToken);

        var phone = order is not null ? await ResolveOrderPhoneAsync(order, cancellationToken) : null;
        if (phone is null)
            return;

        var payload = JsonSerializer.Serialize(new
        {
            returnRequestId = returnRequest.ReturnRequestId,
            orderId = returnRequest.OrderId,
            orderNumber = order?.OrderNumber ?? string.Empty,
            amount = returnRequest.RefundAmount,
            bankReference = returnRequest.RefundReference ?? string.Empty
        });

        await AddIfNotDuplicateAsync(
            OutboxEventTypes.RefundConfirmed,
            phone,
            payload,
            $"refund-confirmed:return:{returnRequest.ReturnRequestId}",
            cancellationToken);
    }

    public async Task EnqueuePayoutPaidAsync(SellerPayout payout, Seller seller, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payout);
        ArgumentNullException.ThrowIfNull(seller);

        var rawPhone = await _unitOfWork.Repository<User>()
            .Query()
            .AsNoTracking()
            .Where(u => u.UserId == seller.UserId)
            .Select(u => u.PhoneNumber)
            .FirstOrDefaultAsync(cancellationToken);

        var phone = IranianPhoneNumber.NormalizeOrNull(rawPhone);
        if (phone is null)
            return;

        var payload = JsonSerializer.Serialize(new
        {
            payoutId = payout.SellerPayoutId,
            sellerId = seller.SellerId,
            netAmount = payout.NetAmount,
            bankReference = payout.Reference ?? string.Empty
        });

        await AddIfNotDuplicateAsync(
            OutboxEventTypes.PayoutPaid,
            phone,
            payload,
            $"payout-paid:{payout.SellerPayoutId}",
            cancellationToken);
    }

    public async Task EnqueueStockAvailableForVariantAsync(int variantId, CancellationToken cancellationToken = default)
    {
        var subRepo = _unitOfWork.Repository<StockAlertSubscription>();
        if (subRepo is null)
            return;

        var pending = await subRepo.ListAsync(
            new Spec<StockAlertSubscription>()
                .Where(s => s.VariantId == variantId && s.NotifiedAtUtc == null)
                .AsTracking(),
            cancellationToken);

        if (pending.Count == 0)
            return;

        var variant = await _unitOfWork.Repository<ProductVariant>()
            .FirstOrDefaultAsync(
                new Spec<ProductVariant>().Where(v => v.VariantId == variantId).Include(v => v.Product),
                cancellationToken);

        var productName = variant?.Product?.Name ?? "محصول";
        var variantName = variant?.Name ?? string.Empty;
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        foreach (var sub in pending)
        {
            var phone = IranianPhoneNumber.NormalizeOrNull(sub.PhoneNumber);
            sub.NotifiedAtUtc = now;
            subRepo.Update(sub);

            if (phone is null)
                continue;

            var payload = JsonSerializer.Serialize(new
            {
                subscriptionId = sub.StockAlertSubscriptionId,
                variantId,
                productName,
                variantName
            });

            await AddIfNotDuplicateAsync(
                OutboxEventTypes.StockAvailable,
                phone,
                payload,
                $"stock-available:{sub.StockAlertSubscriptionId}",
                cancellationToken);
        }
    }

    private async Task<string?> ResolveOrderPhoneAsync(Order order, CancellationToken cancellationToken)
    {
        var fromShipping = IranianPhoneNumber.NormalizeOrNull(order.ShippingPhoneNumber);
        if (fromShipping is not null)
            return fromShipping;

        var customerPhone = await _unitOfWork.Repository<Customer>()
            .Query()
            .AsNoTracking()
            .Where(c => c.CustomerId == order.CustomerId)
            .Select(c => c.User.PhoneNumber)
            .FirstOrDefaultAsync(cancellationToken);

        return IranianPhoneNumber.NormalizeOrNull(customerPhone);
    }

    private async Task AddIfNotDuplicateAsync(
        string eventType,
        string recipientPhone,
        string payloadJson,
        string deduplicationKey,
        CancellationToken cancellationToken)
    {
        var repo = _unitOfWork.Repository<OutboxMessage>();
        var exists = await repo.AnyAsync(o => o.DeduplicationKey == deduplicationKey, cancellationToken);
        if (exists)
            return;

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        await repo.AddAsync(
            new OutboxMessage
            {
                EventType = eventType,
                RecipientPhone = recipientPhone,
                PayloadJson = payloadJson,
                DeduplicationKey = deduplicationKey,
                CreatedAtUtc = now,
                NextAttemptAtUtc = now
            },
            cancellationToken);
    }
}