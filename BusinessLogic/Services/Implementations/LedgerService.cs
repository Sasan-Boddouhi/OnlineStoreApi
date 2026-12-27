using Application.Common.Helpers;
using Application.Entities;
using Application.Interfaces;
using BusinessLogic.DTOs.Finance;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 51 (FIN-07) — دفتر مالی حداقلی. هر رویداد یک سند دوطرفهٔ متوازن است؛ هیچ سند نامتوازنی ذخیره نمی‌شود.
/// مبلغ‌ها ریال کامل‌اند و دفتر فقط الحاقی است (نگهبان در <c>AppDbContext</c>).
/// </summary>
public sealed class LedgerService : ILedgerService
{
    private const int MaxPageSize = 100;

    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<LedgerService> _logger;
    private readonly TimeProvider _timeProvider;

    public LedgerService(IUnitOfWork unitOfWork, ILogger<LedgerService> logger, TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<LedgerTransaction?> PostAsync(LedgerEntry entry, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entry);

        ValidateLines(entry);

        if (await AlreadyPostedAsync(entry, cancellationToken))
        {
            _logger.LogDebug("Ledger entry {Kind} for its source already exists; skipped", entry.Kind);
            return null;
        }

        var transaction = new LedgerTransaction
        {
            Kind = entry.Kind,
            OccurredAtUtc = entry.OccurredAtUtc,
            OrderId = entry.OrderId,
            PaymentId = entry.PaymentId,
            SellerPayoutId = entry.SellerPayoutId,
            SellerDebtId = entry.SellerDebtId,
            OrderSellerGroupId = entry.OrderSellerGroupId,
            SellerId = entry.SellerId,
            ReturnRequestId = entry.ReturnRequestId,
            Description = entry.Description,
            Lines = entry.Lines.Select(l => new LedgerLine
            {
                Account = l.Account,
                SellerId = l.SellerId,
                OrderId = entry.OrderId,
                OccurredAtUtc = entry.OccurredAtUtc,
                Debit = l.Debit,
                Credit = l.Credit
            }).ToList()
        };

        await _unitOfWork.Repository<LedgerTransaction>().AddAsync(transaction, cancellationToken);
        return transaction;
    }

    public Task PostPaymentCapturedAsync(Order order, Payment payment, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(payment);

        var lines = new List<LedgerEntryLine>
        {
            new(LedgerAccounts.GatewayClearing, payment.Amount, 0m)
        };

        if (order.WalletAmountUsed > 0m)
            lines.Add(new LedgerEntryLine(LedgerAccounts.CustomerWallet, order.WalletAmountUsed, 0m));

        var groups = order.SellerGroups.OrderBy(g => g.OrderSellerGroupId).ToList();
        if (groups.Count == 0)
        {
            // دادهٔ قدیمی بدون بستهٔ فروشنده: کل مبلغ به «نگاشت‌نشده» می‌رود تا سند متوازن بماند.
            lines.Add(new LedgerEntryLine(LedgerAccounts.Unallocated, 0m, payment.Amount + order.WalletAmountUsed));
        }
        else
        {
            foreach (var group in groups.Where(g => g.SellerPayable > 0))
                lines.Add(new LedgerEntryLine(LedgerAccounts.SellerPayable, 0m, group.SellerPayable, group.SellerId));

            var commission = groups.Sum(g => g.CommissionAmount);
            if (commission > 0)
                lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCommission, 0m, commission));

            var platformDiscount = groups.Sum(g => g.PlatformDiscountShare);
            if (platformDiscount > 0)
                lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCouponExpense, platformDiscount, 0m));

            AddResidualLine(lines);
        }

        return PostAsync(new LedgerEntry(
            LedgerKinds.PaymentCaptured,
            payment.LastStateChangedAtUtc,
            lines,
            OrderId: order.OrderId,
            PaymentId: payment.PaymentId,
            Description: $"payment {payment.PaymentId} captured for order {order.OrderId}"), cancellationToken)!;
    }

    public Task PostSellerGroupDeliveredAsync(OrderSellerGroup group, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(group);

        if (group.SellerPayable <= 0)
            return Task.CompletedTask;

        var lines = new List<LedgerEntryLine>
        {
            new(LedgerAccounts.SellerPayable, group.SellerPayable, 0m, group.SellerId),
            new(LedgerAccounts.SellerPayableAvailable, 0m, group.SellerPayable, group.SellerId)
        };

        return PostAsync(new LedgerEntry(
            LedgerKinds.SellerGroupDelivered,
            group.DeliveredAt ?? _timeProvider.GetUtcNow().UtcDateTime,
            lines,
            OrderId: group.OrderId,
            OrderSellerGroupId: group.OrderSellerGroupId,
            SellerId: group.SellerId,
            Description: $"seller group {group.OrderSellerGroupId} delivered"), cancellationToken)!;
    }

    public async Task PostRefundRequestedAsync(
        Payment payment,
        Order? order,
        CancellationToken cancellationToken = default,
        decimal? gatewayRefundOverride = null,
        decimal? walletRefundOverride = null)
    {
        ArgumentNullException.ThrowIfNull(payment);

        var gatewayAmount = gatewayRefundOverride.HasValue
            ? Math.Clamp(gatewayRefundOverride.Value, 0m, payment.Amount)
            : payment.Amount;

        if (order is null)
        {
            if (gatewayAmount <= 0m)
                return;

            // سفارش ناشناخته: فقط بدهی به مشتری ثبت می‌شود؛ اثر برداشت قابل معکوس‌کردن در حساب‌های فروشنده نیست.
            await PostAsync(new LedgerEntry(
                LedgerKinds.RefundRequested,
                payment.RefundRequestedAtUtc ?? _timeProvider.GetUtcNow().UtcDateTime,
                new List<LedgerEntryLine>
                {
                    new(LedgerAccounts.Unallocated, gatewayAmount, 0m),
                    new(LedgerAccounts.CustomerRefundPayable, 0m, gatewayAmount)
                },
                PaymentId: payment.PaymentId,
                Description: $"refund requested for payment {payment.PaymentId} without an order"), cancellationToken);
            return;
        }

        var walletAmount = walletRefundOverride.HasValue
            ? Math.Clamp(walletRefundOverride.Value, 0m, order.WalletAmountUsed)
            : order.WalletAmountUsed;

        if (gatewayAmount <= 0m && walletAmount <= 0m)
            return;

        var originalTotal = payment.Amount + order.WalletAmountUsed;
        var refundTotal = gatewayAmount + walletAmount;
        var isFullRefund = originalTotal <= 0m || refundTotal >= originalTotal;

        var groups = order.SellerGroups.OrderBy(g => g.OrderSellerGroupId).ToList();
        var lines = new List<LedgerEntryLine>();

        // اگر بسته تسویهٔ ساخته‌شده یا سند تحویل دفتر مالی دارد، تحویل رخ داده و سهمش در «آمادهٔ تسویه» است؛ وگرنه در «قابل پرداخت».
        var deliveredGroupIds = await GetDeliveredGroupIdsAsync(
            groups.Select(g => g.OrderSellerGroupId).ToList(),
            cancellationToken);

        foreach (var group in groups.Where(g => g.SellerPayable > 0))
        {
            var account = deliveredGroupIds.Contains(group.OrderSellerGroupId)
                ? LedgerAccounts.SellerPayableAvailable
                : LedgerAccounts.SellerPayable;
            var payablePortion = isFullRefund
                ? group.SellerPayable
                : AllocateProportion(group.SellerPayable, refundTotal, originalTotal);
            if (payablePortion > 0)
                lines.Add(new LedgerEntryLine(account, payablePortion, 0m, group.SellerId));
        }

        var commissionTotal = groups.Sum(g => g.CommissionAmount);
        var commission = isFullRefund
            ? commissionTotal
            : AllocateProportion(commissionTotal, refundTotal, originalTotal);
        if (commission > 0)
            lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCommission, commission, 0m));

        var platformDiscountTotal = groups.Sum(g => g.PlatformDiscountShare);
        var platformDiscount = isFullRefund
            ? platformDiscountTotal
            : AllocateProportion(platformDiscountTotal, refundTotal, originalTotal);
        if (platformDiscount > 0)
            lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCouponExpense, 0m, platformDiscount));

        if (gatewayAmount > 0m)
            lines.Add(new LedgerEntryLine(LedgerAccounts.CustomerRefundPayable, 0m, gatewayAmount));
        if (walletAmount > 0m)
            lines.Add(new LedgerEntryLine(LedgerAccounts.CustomerWallet, 0m, walletAmount));
        AddResidualLine(lines);

        await PostAsync(new LedgerEntry(
            LedgerKinds.RefundRequested,
            payment.RefundRequestedAtUtc ?? _timeProvider.GetUtcNow().UtcDateTime,
            lines,
            OrderId: order.OrderId,
            PaymentId: payment.PaymentId,
            Description: isFullRefund
                ? $"refund requested for payment {payment.PaymentId} (order {order.OrderId})"
                : $"remaining refund requested for payment {payment.PaymentId} (order {order.OrderId})"), cancellationToken);
    }

    public Task PostRefundConfirmedAsync(Payment payment, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payment);

        var lines = new List<LedgerEntryLine>
        {
            new(LedgerAccounts.CustomerRefundPayable, payment.Amount, 0m),
            new(LedgerAccounts.Bank, 0m, payment.Amount)
        };

        return PostAsync(new LedgerEntry(
            LedgerKinds.RefundConfirmed,
            payment.RefundedAtUtc ?? _timeProvider.GetUtcNow().UtcDateTime,
            lines,
            OrderId: payment.OrderId,
            PaymentId: payment.PaymentId,
            Description: $"refund confirmed for payment {payment.PaymentId}"), cancellationToken)!;
    }

    public Task PostWalletOrderPaidAsync(Order order, DateTime paidAtUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);

        if (order.WalletAmountUsed <= 0m)
            return Task.CompletedTask;

        var lines = new List<LedgerEntryLine>
        {
            new(LedgerAccounts.CustomerWallet, order.WalletAmountUsed, 0m)
        };

        var groups = order.SellerGroups.OrderBy(g => g.OrderSellerGroupId).ToList();
        if (groups.Count == 0)
        {
            lines.Add(new LedgerEntryLine(LedgerAccounts.Unallocated, 0m, order.WalletAmountUsed));
        }
        else
        {
            foreach (var group in groups.Where(g => g.SellerPayable > 0))
                lines.Add(new LedgerEntryLine(LedgerAccounts.SellerPayable, 0m, group.SellerPayable, group.SellerId));

            var commission = groups.Sum(g => g.CommissionAmount);
            if (commission > 0)
                lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCommission, 0m, commission));

            var platformDiscount = groups.Sum(g => g.PlatformDiscountShare);
            if (platformDiscount > 0)
                lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCouponExpense, platformDiscount, 0m));

            AddResidualLine(lines);
        }

        return PostAsync(new LedgerEntry(
            LedgerKinds.WalletOrderPaid,
            paidAtUtc,
            lines,
            OrderId: order.OrderId,
            Description: $"order {order.OrderId} paid in full via customer wallet"), cancellationToken)!;
    }

    public async Task PostWalletOrderRefundedAsync(Order order, DateTime occurredAtUtc, CancellationToken cancellationToken = default, decimal? walletAmountOverride = null)
    {
        ArgumentNullException.ThrowIfNull(order);

        var refundAmount = walletAmountOverride ?? order.WalletAmountUsed;
        if (order.WalletAmountUsed <= 0m || refundAmount <= 0m)
            return;

        refundAmount = Math.Min(refundAmount, order.WalletAmountUsed);
        var isFullRefund = refundAmount >= order.WalletAmountUsed;

        var groups = order.SellerGroups.OrderBy(g => g.OrderSellerGroupId).ToList();
        var lines = new List<LedgerEntryLine>();

        var deliveredGroupIds = await GetDeliveredGroupIdsAsync(
            groups.Select(g => g.OrderSellerGroupId).ToList(),
            cancellationToken);

        foreach (var group in groups.Where(g => g.SellerPayable > 0))
        {
            var account = deliveredGroupIds.Contains(group.OrderSellerGroupId)
                ? LedgerAccounts.SellerPayableAvailable
                : LedgerAccounts.SellerPayable;
            var payablePortion = isFullRefund
                ? group.SellerPayable
                : AllocateProportion(group.SellerPayable, refundAmount, order.WalletAmountUsed);
            if (payablePortion > 0)
                lines.Add(new LedgerEntryLine(account, payablePortion, 0m, group.SellerId));
        }

        var commissionTotal = groups.Sum(g => g.CommissionAmount);
        var commission = isFullRefund
            ? commissionTotal
            : AllocateProportion(commissionTotal, refundAmount, order.WalletAmountUsed);
        if (commission > 0)
            lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCommission, commission, 0m));

        var platformDiscountTotal = groups.Sum(g => g.PlatformDiscountShare);
        var platformDiscount = isFullRefund
            ? platformDiscountTotal
            : AllocateProportion(platformDiscountTotal, refundAmount, order.WalletAmountUsed);
        if (platformDiscount > 0)
            lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCouponExpense, 0m, platformDiscount));

        lines.Add(new LedgerEntryLine(LedgerAccounts.CustomerWallet, 0m, refundAmount));
        AddResidualLine(lines);

        await PostAsync(new LedgerEntry(
            LedgerKinds.WalletOrderRefunded,
            occurredAtUtc,
            lines,
            OrderId: order.OrderId,
            Description: isFullRefund
                ? $"wallet-paid order {order.OrderId} reversed to customer wallet"
                : $"wallet-paid order {order.OrderId} remaining balance refunded to customer wallet"), cancellationToken);
    }

    public Task PostBankTransferConfirmedAsync(Order order, DateTime paidAtUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);

        var bankAmount = order.GatewayPayableAmount;
        var walletAmount = order.WalletAmountUsed;
        if (bankAmount <= 0m && walletAmount <= 0m)
            return Task.CompletedTask;

        var lines = new List<LedgerEntryLine>();
        if (bankAmount > 0m)
            lines.Add(new LedgerEntryLine(LedgerAccounts.Bank, bankAmount, 0m));
        if (walletAmount > 0m)
            lines.Add(new LedgerEntryLine(LedgerAccounts.CustomerWallet, walletAmount, 0m));

        var groups = order.SellerGroups.OrderBy(g => g.OrderSellerGroupId).ToList();
        if (groups.Count == 0)
        {
            lines.Add(new LedgerEntryLine(LedgerAccounts.Unallocated, 0m, bankAmount + walletAmount));
        }
        else
        {
            foreach (var group in groups.Where(g => g.SellerPayable > 0))
                lines.Add(new LedgerEntryLine(LedgerAccounts.SellerPayable, 0m, group.SellerPayable, group.SellerId));

            var commission = groups.Sum(g => g.CommissionAmount);
            if (commission > 0)
                lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCommission, 0m, commission));

            var platformDiscount = groups.Sum(g => g.PlatformDiscountShare);
            if (platformDiscount > 0)
                lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCouponExpense, platformDiscount, 0m));

            AddResidualLine(lines);
        }

        return PostAsync(new LedgerEntry(
            LedgerKinds.BankTransferConfirmed,
            paidAtUtc,
            lines,
            OrderId: order.OrderId,
            Description: $"bank transfer confirmed for order {order.OrderId}"), cancellationToken)!;
    }

    public Task PostBankTransferRefundedAsync(
        Order order,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken = default,
        decimal? bankAmountOverride = null,
        decimal? walletAmountOverride = null)
        => PostOrderDirectRefundAsync(order, occurredAtUtc, LedgerKinds.BankTransferRefunded,
            $"bank-transfer order {order.OrderId} reversed to refund payable", cancellationToken, bankAmountOverride, walletAmountOverride);

    public Task PostCodCollectedAsync(Order order, DateTime paidAtUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(order);

        var bankAmount = order.GatewayPayableAmount;
        var walletAmount = order.WalletAmountUsed;
        if (bankAmount <= 0m && walletAmount <= 0m)
            return Task.CompletedTask;

        var lines = new List<LedgerEntryLine>();
        if (bankAmount > 0m)
            lines.Add(new LedgerEntryLine(LedgerAccounts.Bank, bankAmount, 0m));
        if (walletAmount > 0m)
            lines.Add(new LedgerEntryLine(LedgerAccounts.CustomerWallet, walletAmount, 0m));

        var groups = order.SellerGroups.OrderBy(g => g.OrderSellerGroupId).ToList();
        if (groups.Count == 0)
        {
            lines.Add(new LedgerEntryLine(LedgerAccounts.Unallocated, 0m, bankAmount + walletAmount));
        }
        else
        {
            foreach (var group in groups.Where(g => g.SellerPayable > 0))
                lines.Add(new LedgerEntryLine(LedgerAccounts.SellerPayable, 0m, group.SellerPayable, group.SellerId));

            var commission = groups.Sum(g => g.CommissionAmount);
            if (commission > 0)
                lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCommission, 0m, commission));

            var platformDiscount = groups.Sum(g => g.PlatformDiscountShare);
            if (platformDiscount > 0)
                lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCouponExpense, platformDiscount, 0m));

            AddResidualLine(lines);
        }

        return PostAsync(new LedgerEntry(
            LedgerKinds.CodCollected,
            paidAtUtc,
            lines,
            OrderId: order.OrderId,
            Description: $"COD payment collected for order {order.OrderId}"), cancellationToken)!;
    }

    public Task PostCodRefundedAsync(
        Order order,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken = default,
        decimal? bankAmountOverride = null,
        decimal? walletAmountOverride = null)
        => PostOrderDirectRefundAsync(order, occurredAtUtc, LedgerKinds.CodRefunded,
            $"collected COD order {order.OrderId} reversed to refund payable", cancellationToken, bankAmountOverride, walletAmountOverride);

    private async Task PostOrderDirectRefundAsync(
        Order order,
        DateTime occurredAtUtc,
        string kind,
        string description,
        CancellationToken cancellationToken,
        decimal? bankAmountOverride = null,
        decimal? walletAmountOverride = null)
    {
        ArgumentNullException.ThrowIfNull(order);

        var bankAmount = bankAmountOverride.HasValue
            ? Math.Clamp(bankAmountOverride.Value, 0m, order.GatewayPayableAmount)
            : order.GatewayPayableAmount;
        var walletAmount = walletAmountOverride.HasValue
            ? Math.Clamp(walletAmountOverride.Value, 0m, order.WalletAmountUsed)
            : order.WalletAmountUsed;
        if (bankAmount <= 0m && walletAmount <= 0m)
            return;

        var originalTotal = order.GatewayPayableAmount + order.WalletAmountUsed;
        var refundTotal = bankAmount + walletAmount;
        var isFullRefund = originalTotal <= 0m || refundTotal >= originalTotal;

        var groups = order.SellerGroups.OrderBy(g => g.OrderSellerGroupId).ToList();
        var lines = new List<LedgerEntryLine>();

        var deliveredGroupIds = await GetDeliveredGroupIdsAsync(
            groups.Select(g => g.OrderSellerGroupId).ToList(),
            cancellationToken);

        foreach (var group in groups.Where(g => g.SellerPayable > 0))
        {
            var account = deliveredGroupIds.Contains(group.OrderSellerGroupId)
                ? LedgerAccounts.SellerPayableAvailable
                : LedgerAccounts.SellerPayable;
            var payablePortion = isFullRefund
                ? group.SellerPayable
                : AllocateProportion(group.SellerPayable, refundTotal, originalTotal);
            if (payablePortion > 0)
                lines.Add(new LedgerEntryLine(account, payablePortion, 0m, group.SellerId));
        }

        var commissionTotal = groups.Sum(g => g.CommissionAmount);
        var commission = isFullRefund
            ? commissionTotal
            : AllocateProportion(commissionTotal, refundTotal, originalTotal);
        if (commission > 0)
            lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCommission, commission, 0m));

        var platformDiscountTotal = groups.Sum(g => g.PlatformDiscountShare);
        var platformDiscount = isFullRefund
            ? platformDiscountTotal
            : AllocateProportion(platformDiscountTotal, refundTotal, originalTotal);
        if (platformDiscount > 0)
            lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCouponExpense, 0m, platformDiscount));

        if (bankAmount > 0m)
            lines.Add(new LedgerEntryLine(LedgerAccounts.CustomerRefundPayable, 0m, bankAmount));
        if (walletAmount > 0m)
            lines.Add(new LedgerEntryLine(LedgerAccounts.CustomerWallet, 0m, walletAmount));

        AddResidualLine(lines);

        await PostAsync(new LedgerEntry(
            kind,
            occurredAtUtc,
            lines,
            OrderId: order.OrderId,
            Description: description), cancellationToken);
    }

    public Task PostPayoutPaidAsync(SellerPayout payout, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(payout);

        if (payout.Amount <= 0)
            return Task.CompletedTask;

        var lines = new List<LedgerEntryLine>
        {
            new(LedgerAccounts.SellerPayableAvailable, payout.Amount, 0m, payout.SellerId)
        };

        if (payout.NetAmount > 0)
            lines.Add(new LedgerEntryLine(LedgerAccounts.Bank, 0m, payout.NetAmount));

        if (payout.DebtOffsetAmount > 0)
            lines.Add(new LedgerEntryLine(LedgerAccounts.SellerDebtReceivable, 0m, payout.DebtOffsetAmount, payout.SellerId));

        AddResidualLine(lines);

        return PostAsync(new LedgerEntry(
            LedgerKinds.PayoutPaid,
            payout.PaidAt ?? _timeProvider.GetUtcNow().UtcDateTime,
            lines,
            OrderId: payout.OrderSellerGroup?.OrderId,
            SellerPayoutId: payout.SellerPayoutId,
            SellerId: payout.SellerId,
            Description: $"payout {payout.SellerPayoutId} paid to seller {payout.SellerId}"), cancellationToken)!;
    }

    public Task PostSellerDebtCreatedAsync(SellerDebt debt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(debt);

        if (debt.OriginalAmount <= 0)
            return Task.CompletedTask;

        var lines = new List<LedgerEntryLine>
        {
            new(LedgerAccounts.SellerDebtReceivable, debt.OriginalAmount, 0m, debt.SellerId),
            new(LedgerAccounts.SellerPayableAvailable, 0m, debt.OriginalAmount, debt.SellerId)
        };

        return PostAsync(new LedgerEntry(
            LedgerKinds.SellerDebtCreated,
            debt.CreatedAtUtc,
            lines,
            SellerDebtId: debt.SellerDebtId,
            SellerId: debt.SellerId,
            Description: $"seller debt {debt.SellerDebtId} created for seller {debt.SellerId}"), cancellationToken)!;
    }

    public Task PostSellerDebtCancelledAsync(SellerDebt debt, decimal waivedAmount, DateTime cancelledAtUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(debt);

        if (waivedAmount <= 0)
            return Task.CompletedTask;

        var lines = new List<LedgerEntryLine>
        {
            new(LedgerAccounts.SellerPayableAvailable, waivedAmount, 0m, debt.SellerId),
            new(LedgerAccounts.SellerDebtReceivable, 0m, waivedAmount, debt.SellerId)
        };

        return PostAsync(new LedgerEntry(
            LedgerKinds.SellerDebtCancelled,
            cancelledAtUtc,
            lines,
            SellerDebtId: debt.SellerDebtId,
            SellerId: debt.SellerId,
            Description: $"seller debt {debt.SellerDebtId} cancelled because pending payout was cancelled"), cancellationToken)!;
    }

    public async Task PostReturnRefundRequestedAsync(
        ReturnRequest request,
        Order order,
        OrderSellerGroup group,
        CancellationToken cancellationToken = default,
        bool refundedToWallet = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(group);

        if (request.RefundAmount <= 0)
            return;

        var groupItems = order.OrderItems
            .Where(i => i.OrderSellerGroupId == group.OrderSellerGroupId)
            .ToList();
        var groupTotal = groupItems.Sum(i => i.TotalPrice);

        var returnedTotal = request.Items.Sum(item =>
        {
            var orderItem = groupItems.FirstOrDefault(i => i.OrderItemId == item.OrderItemId);
            return orderItem is null || orderItem.Quantity <= 0
                ? 0m
                : RialMoney.Round(orderItem.TotalPrice * item.Quantity / orderItem.Quantity);
        });

        var commissionReversed = AllocateProportion(group.CommissionAmount, returnedTotal, groupTotal);
        var platformDiscountReversed = AllocateProportion(group.PlatformDiscountShare, returnedTotal, groupTotal);

        var lines = new List<LedgerEntryLine>
        {
            // سهم فروشنده از اقلام مرجوعی از «آمادهٔ تسویه» او کم می‌شود (مرجوعی فقط برای بستهٔ تحویل‌شده است).
            new(LedgerAccounts.SellerPayableAvailable, request.SellerClawbackAmount, 0m, group.SellerId)
        };

        if (commissionReversed > 0)
            lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCommission, commissionReversed, 0m));

        if (platformDiscountReversed > 0)
            lines.Add(new LedgerEntryLine(LedgerAccounts.PlatformCouponExpense, 0m, platformDiscountReversed));

        // Phase 17 (Batch 114): مرجوعی کامل کیف پول فوراً به CustomerWallet بستانکار می‌شود نه CustomerRefundPayable.
        var refundAccount = refundedToWallet ? LedgerAccounts.CustomerWallet : LedgerAccounts.CustomerRefundPayable;
        lines.Add(new LedgerEntryLine(refundAccount, 0m, request.RefundAmount));
        AddResidualLine(lines);

        await PostAsync(new LedgerEntry(
            LedgerKinds.ReturnRefundRequested,
            request.RefundRequestedAtUtc ?? _timeProvider.GetUtcNow().UtcDateTime,
            lines,
            OrderId: order.OrderId,
            SellerId: group.SellerId,
            ReturnRequestId: request.ReturnRequestId,
            Description: $"return refund requested for {request.ReturnNumber} (order {order.OrderId}, group {group.OrderSellerGroupId})"),
            cancellationToken);
    }

    public Task PostReturnRefundConfirmedAsync(ReturnRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.RefundAmount <= 0)
            return Task.CompletedTask;

        var lines = new List<LedgerEntryLine>
        {
            new(LedgerAccounts.CustomerRefundPayable, request.RefundAmount, 0m),
            new(LedgerAccounts.Bank, 0m, request.RefundAmount)
        };

        return PostAsync(new LedgerEntry(
            LedgerKinds.ReturnRefundConfirmed,
            request.RefundedAtUtc ?? _timeProvider.GetUtcNow().UtcDateTime,
            lines,
            OrderId: request.OrderId,
            ReturnRequestId: request.ReturnRequestId,
            Description: $"return refund confirmed for {request.ReturnNumber} (order {request.OrderId})"),
            cancellationToken)!;
    }

    /// <summary>سهم متناسب یک مبلغ کل برای بخش مرجوع‌شده، با گرد کردن ریال کامل.</summary>
    private static decimal AllocateProportion(decimal total, decimal part, decimal whole)
        => total <= 0 || whole <= 0 ? 0m : RialMoney.Round(total * part / whole);

    public async Task<PagedResult<LedgerTransactionDto>> GetLedgerAsync(
        int pageNumber,
        int pageSize,
        int? orderId = null,
        int? sellerId = null,
        string? account = null,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        CancellationToken cancellationToken = default)
    {
        (pageNumber, pageSize) = NormalizePaging(pageNumber, pageSize);

        var query = _unitOfWork.Repository<LedgerTransaction>().Query().AsNoTracking();

        if (orderId.HasValue)
            query = query.Where(t => t.OrderId == orderId.Value || t.Lines.Any(l => l.OrderId == orderId.Value));

        if (sellerId.HasValue)
            query = query.Where(t => t.SellerId == sellerId.Value || t.Lines.Any(l => l.SellerId == sellerId.Value));

        if (!string.IsNullOrWhiteSpace(account))
            query = query.Where(t => t.Lines.Any(l => l.Account == account));

        if (fromUtc.HasValue)
            query = query.Where(t => t.OccurredAtUtc >= fromUtc.Value);

        if (toUtc.HasValue)
            query = query.Where(t => t.OccurredAtUtc <= toUtc.Value);

        var total = await query.CountAsync(cancellationToken);

        var rows = await query
            .OrderByDescending(t => t.OccurredAtUtc)
            .ThenByDescending(t => t.LedgerTransactionId)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Include(t => t.Lines)
            .ToListAsync(cancellationToken);

        return new PagedResult<LedgerTransactionDto>
        {
            Items = rows.Select(ToDto).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    public async Task<TrialBalanceDto> GetTrialBalanceAsync(
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        CancellationToken cancellationToken = default)
    {
        var query = _unitOfWork.Repository<LedgerLine>().Query().AsNoTracking();

        if (fromUtc.HasValue)
            query = query.Where(l => l.OccurredAtUtc >= fromUtc.Value);

        if (toUtc.HasValue)
            query = query.Where(l => l.OccurredAtUtc <= toUtc.Value);

        var rows = await query
            .GroupBy(l => new { l.Account, l.SellerId })
            .Select(g => new TrialBalanceRowDto
            {
                Account = g.Key.Account,
                SellerId = g.Key.SellerId,
                // SQLite نمی‌تواند decimal را جمع بزند؛ مبالغ ریال کامل‌اند و جمع bigint امن است.
                DebitTotal = g.Sum(l => (long)l.Debit),
                CreditTotal = g.Sum(l => (long)l.Credit)
            })
            .ToListAsync(cancellationToken);

        foreach (var row in rows)
            row.Balance = row.DebitTotal - row.CreditTotal;

        return new TrialBalanceDto
        {
            FromUtc = fromUtc,
            ToUtc = toUtc,
            Rows = rows.OrderBy(r => r.Account).ThenBy(r => r.SellerId).ToList(),
            TotalDebit = rows.Sum(r => r.DebitTotal),
            TotalCredit = rows.Sum(r => r.CreditTotal)
        };
    }

    // ==================== helpers ====================

    private static void ValidateLines(LedgerEntry entry)
    {
        if (entry.Lines.Count < 2)
            throw new InvalidOperationException($"Ledger entry {entry.Kind} must have at least two lines.");

        foreach (var line in entry.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Account))
                throw new InvalidOperationException($"Ledger entry {entry.Kind} has a line without an account.");

            if (!RialMoney.IsWhole(line.Debit) || !RialMoney.IsWhole(line.Credit))
                throw new InvalidOperationException($"Ledger entry {entry.Kind} has a fractional Rial amount.");

            if (line.Debit < 0 || line.Credit < 0)
                throw new InvalidOperationException($"Ledger entry {entry.Kind} has a negative amount.");

            if (line.Debit > 0 && line.Credit > 0)
                throw new InvalidOperationException($"Ledger entry {entry.Kind} has a line with both debit and credit.");

            if (line.Debit == 0 && line.Credit == 0)
                throw new InvalidOperationException($"Ledger entry {entry.Kind} has an empty line.");
        }

        var debit = entry.Lines.Sum(l => l.Debit);
        var credit = entry.Lines.Sum(l => l.Credit);
        if (debit != credit)
            throw new InvalidOperationException(
                $"Ledger entry {entry.Kind} is not balanced: debit {debit} != credit {credit}.");
    }

    /// <summary>
    /// اختلاف گردآوری (دادهٔ قدیمی یا پرداخت جزئی) به «نگاشت‌نشده» می‌رود تا سند متوازن بماند؛
    /// هرگز اثر فروشنده/کمیسیون/کوپن را دست‌کاری نمی‌کند.
    /// </summary>
    private static void AddResidualLine(List<LedgerEntryLine> lines)
    {
        var debit = lines.Sum(l => l.Debit);
        var credit = lines.Sum(l => l.Credit);

        if (debit < credit)
            lines.Add(new LedgerEntryLine(LedgerAccounts.Unallocated, credit - debit, 0m));
        else if (credit < debit)
            lines.Add(new LedgerEntryLine(LedgerAccounts.Unallocated, 0m, debit - credit));
    }

    private async Task<bool> AlreadyPostedAsync(LedgerEntry entry, CancellationToken cancellationToken)
    {
        var repository = _unitOfWork.Repository<LedgerTransaction>();

        var orderScopedOnly = entry.PaymentId is null
            && entry.SellerPayoutId is null
            && entry.SellerDebtId is null
            && entry.OrderSellerGroupId is null
            && entry.ReturnRequestId is null
            && entry.OrderId is not null;

        return await repository.AnyAsync(t =>
            t.Kind == entry.Kind &&
            ((entry.PaymentId != null && t.PaymentId == entry.PaymentId) ||
             (entry.SellerPayoutId != null && t.SellerPayoutId == entry.SellerPayoutId) ||
             (entry.SellerDebtId != null && t.SellerDebtId == entry.SellerDebtId) ||
             (entry.OrderSellerGroupId != null && t.OrderSellerGroupId == entry.OrderSellerGroupId) ||
             (entry.ReturnRequestId != null && t.ReturnRequestId == entry.ReturnRequestId) ||
             (orderScopedOnly && t.OrderId == entry.OrderId)),
            cancellationToken);
    }

    private static LedgerTransactionDto ToDto(LedgerTransaction transaction) => new()
    {
        LedgerTransactionId = transaction.LedgerTransactionId,
        Kind = transaction.Kind,
        OccurredAtUtc = transaction.OccurredAtUtc,
        OrderId = transaction.OrderId,
        PaymentId = transaction.PaymentId,
        SellerPayoutId = transaction.SellerPayoutId,
        SellerDebtId = transaction.SellerDebtId,
        OrderSellerGroupId = transaction.OrderSellerGroupId,
        SellerId = transaction.SellerId,
        ReturnRequestId = transaction.ReturnRequestId,
        Description = transaction.Description,
        Lines = transaction.Lines
            .OrderBy(l => l.LedgerLineId)
            .Select(l => new LedgerLineDto
            {
                Account = l.Account,
                SellerId = l.SellerId,
                Debit = l.Debit,
                Credit = l.Credit
            })
            .ToList()
    };

    private async Task<HashSet<int>> GetDeliveredGroupIdsAsync(
        IReadOnlyCollection<int> groupIds,
        CancellationToken cancellationToken)
    {
        if (groupIds.Count == 0)
            return new HashSet<int>();

        // Phase 17 (Batch 116): در حالت SingleVendor برای فروشندهٔ رسمی SellerPayout صوری ساخته نمی‌شود؛
        // پس منبع حقیقتِ تحویل، اجتماع سند SellerGroupDelivered دفتر مالی و SellerPayoutهای قدیمی است.
        var payoutGroupIds = await _unitOfWork.Repository<SellerPayout>().Query().AsNoTracking()
            .Where(p => p.OrderSellerGroupId != null && groupIds.Contains(p.OrderSellerGroupId.Value))
            .Select(p => p.OrderSellerGroupId!.Value)
            .ToListAsync(cancellationToken);

        var ledgerGroupIds = await _unitOfWork.Repository<LedgerTransaction>().Query().AsNoTracking()
            .Where(t => t.Kind == LedgerKinds.SellerGroupDelivered
                        && t.OrderSellerGroupId != null
                        && groupIds.Contains(t.OrderSellerGroupId.Value))
            .Select(t => t.OrderSellerGroupId!.Value)
            .ToListAsync(cancellationToken);

        return payoutGroupIds.Concat(ledgerGroupIds).ToHashSet();
    }

    private static (int PageNumber, int PageSize) NormalizePaging(int pageNumber, int pageSize)
        => (Math.Max(1, pageNumber), Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, MaxPageSize));
}