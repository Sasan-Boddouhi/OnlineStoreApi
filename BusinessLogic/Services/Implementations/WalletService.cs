using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.DTOs.Wallet;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Implementations;

/// <summary>Phase 17 (Batch 105): پیاده‌سازی کیف پول مشتری با حفاظت هم‌زمانی RowVersion و idempotency.</summary>
public sealed class WalletService : IWalletService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;
    private readonly TimeProvider _timeProvider;

    public WalletService(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<decimal> GetBalanceAsync(int userId, CancellationToken cancellationToken = default)
    {
        var wallet = await _unitOfWork.Repository<Wallet>()
            .Query()
            .AsNoTracking()
            .Where(w => w.UserId == userId)
            .Select(w => new { w.BalanceRial })
            .FirstOrDefaultAsync(cancellationToken);

        return wallet?.BalanceRial ?? 0m;
    }

    public async Task<decimal> GetRefundedAmountForOrderAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var amounts = await _unitOfWork.Repository<WalletTransaction>()
            .Query()
            .AsNoTracking()
            .Where(t => t.OrderId == orderId
                        && (t.Type == WalletTransactionType.OrderCancelRefund || t.Type == WalletTransactionType.ReturnRefund)
                        && t.AmountRial > 0m)
            .Select(t => t.AmountRial)
            .ToListAsync(cancellationToken);

        return amounts.Sum();
    }

    public async Task<WalletSummaryDto> GetSummaryAsync(
        int userId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100);

        if (!await _unitOfWork.Repository<User>().AnyAsync(u => u.UserId == userId, cancellationToken))
            throw new NotFoundException("کاربر یافت نشد.", "USER_NOT_FOUND");

        var wallet = await _unitOfWork.Repository<Wallet>()
            .FirstOrDefaultAsync(new Spec<Wallet>().Where(w => w.UserId == userId), cancellationToken);

        if (wallet is null)
        {
            return new WalletSummaryDto
            {
                UserId = userId,
                BalanceRial = 0m,
                UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
                Transactions = new PagedResult<WalletTransactionDto>
                {
                    Items = Array.Empty<WalletTransactionDto>(),
                    PageNumber = pageNumber,
                    PageSize = pageSize,
                    TotalCount = 0
                }
            };
        }

        var query = _unitOfWork.Repository<WalletTransaction>()
            .Query()
            .AsNoTracking()
            .Where(t => t.WalletId == wallet.WalletId);

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(t => t.CreatedAtUtc)
            .ThenByDescending(t => t.WalletTransactionId)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .Select(t => new WalletTransactionDto
            {
                WalletTransactionId = t.WalletTransactionId,
                Type = t.Type,
                AmountRial = t.AmountRial,
                BalanceAfterRial = t.BalanceAfterRial,
                OrderId = t.OrderId,
                Reference = t.Reference,
                Note = t.Note,
                CreatedAtUtc = t.CreatedAtUtc
            })
            .ToListAsync(cancellationToken);

        return new WalletSummaryDto
        {
            UserId = userId,
            BalanceRial = wallet.BalanceRial,
            UpdatedAtUtc = wallet.UpdatedAtUtc,
            Transactions = new PagedResult<WalletTransactionDto>
            {
                Items = items,
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalCount = total
            }
        };
    }

    public async Task<WalletTransactionDto> AdjustByAdminAsync(
        int targetUserId,
        AdjustWalletRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.AmountRial == 0m || !RialMoney.IsWhole(request.AmountRial))
            throw new UnprocessableEntityException("مبلغ تراکنش کیف پول باید عدد صحیح و غیرصفر ریال باشد.", "INVALID_WALLET_AMOUNT");

        if (!await _unitOfWork.Repository<User>().AnyAsync(u => u.UserId == targetUserId, cancellationToken))
            throw new NotFoundException("کاربر یافت نشد.", "USER_NOT_FOUND");

        var dedupKey = string.IsNullOrWhiteSpace(request.DeduplicationKey) ? null : request.DeduplicationKey.Trim();
        if (dedupKey is not null)
        {
            var existing = await _unitOfWork.Repository<WalletTransaction>()
                .FirstOrDefaultAsync(new Spec<WalletTransaction>().Where(t => t.DeduplicationKey == dedupKey), cancellationToken);
            if (existing is not null)
                return MapDto(existing);
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var wallet = await GetOrCreateTrackedWalletAsync(targetUserId, now, cancellationToken);

        WalletTransactionType txType;
        if (request.AmountRial > 0m)
        {
            wallet.Credit(request.AmountRial, now);
            txType = request.IsCashback ? WalletTransactionType.Cashback : WalletTransactionType.AdminCredit;
        }
        else
        {
            wallet.Debit(Math.Abs(request.AmountRial), now);
            txType = WalletTransactionType.AdminDebit;
        }

        var tx = new WalletTransaction
        {
            Wallet = wallet,
            Type = txType,
            AmountRial = request.AmountRial,
            BalanceAfterRial = wallet.BalanceRial,
            ActorUserId = _currentUser.TryGetCurrentUserId(),
            Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            DeduplicationKey = dedupKey,
            CreatedAtUtc = now
        };

        await _unitOfWork.Repository<WalletTransaction>().AddAsync(tx, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return MapDto(tx);
    }

    public async Task<WalletTransaction> DebitForOrderInTransactionAsync(
        int userId,
        int orderId,
        decimal amountRial,
        string? note,
        CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var wallet = await GetOrCreateTrackedWalletAsync(userId, now, cancellationToken);
        wallet.Debit(amountRial, now);

        var tx = new WalletTransaction
        {
            Wallet = wallet,
            Type = WalletTransactionType.OrderPayment,
            AmountRial = -amountRial,
            BalanceAfterRial = wallet.BalanceRial,
            OrderId = orderId,
            ActorUserId = userId,
            Note = note ?? $"پرداخت سفارش #{orderId}",
            DeduplicationKey = $"order-pay:{orderId}",
            CreatedAtUtc = now
        };

        await _unitOfWork.Repository<WalletTransaction>().AddAsync(tx, cancellationToken);
        return tx;
    }

    public async Task<WalletTransaction?> RefundOrderInTransactionAsync(
        int userId,
        int orderId,
        decimal amountRial,
        WalletTransactionType refundType,
        string? note,
        CancellationToken cancellationToken = default,
        string? deduplicationKey = null)
    {
        if (amountRial <= 0m)
            return null;

        var dedupKey = string.IsNullOrWhiteSpace(deduplicationKey) ? $"order-refund:{orderId}" : deduplicationKey.Trim();
        var alreadyRefunded = await _unitOfWork.Repository<WalletTransaction>()
            .AnyAsync(t => t.DeduplicationKey == dedupKey, cancellationToken);

        if (alreadyRefunded)
            return null;

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var wallet = await GetOrCreateTrackedWalletAsync(userId, now, cancellationToken);
        wallet.Credit(amountRial, now);

        var tx = new WalletTransaction
        {
            Wallet = wallet,
            Type = refundType,
            AmountRial = amountRial,
            BalanceAfterRial = wallet.BalanceRial,
            OrderId = orderId,
            ActorUserId = _currentUser.TryGetCurrentUserId(),
            Note = note ?? $"بازگشت اعتبار کیف پول سفارش #{orderId}",
            DeduplicationKey = dedupKey,
            CreatedAtUtc = now
        };

        await _unitOfWork.Repository<WalletTransaction>().AddAsync(tx, cancellationToken);
        return tx;
    }

    public async Task<WalletTransaction?> CreditInTransactionAsync(
        int userId,
        decimal amountRial,
        WalletTransactionType type,
        string deduplicationKey,
        string? reference = null,
        string? note = null,
        CancellationToken cancellationToken = default)
    {
        if (amountRial <= 0m)
            return null;

        if (!RialMoney.IsWhole(amountRial))
            throw new UnprocessableEntityException("مبلغ تراکنش کیف پول باید ریال کامل باشد.", "INVALID_WALLET_AMOUNT");

        var dedupKey = deduplicationKey.Trim();
        var exists = await _unitOfWork.Repository<WalletTransaction>()
            .AnyAsync(t => t.DeduplicationKey == dedupKey, cancellationToken);
        if (exists)
            return null;

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var wallet = await GetOrCreateTrackedWalletAsync(userId, now, cancellationToken);
        wallet.Credit(amountRial, now);

        var tx = new WalletTransaction
        {
            Wallet = wallet,
            Type = type,
            AmountRial = amountRial,
            BalanceAfterRial = wallet.BalanceRial,
            ActorUserId = _currentUser.TryGetCurrentUserId(),
            Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim(),
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            DeduplicationKey = dedupKey,
            CreatedAtUtc = now
        };

        await _unitOfWork.Repository<WalletTransaction>().AddAsync(tx, cancellationToken);
        return tx;
    }

    private async Task<Wallet> GetOrCreateTrackedWalletAsync(int userId, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var wallet = await _unitOfWork.Repository<Wallet>()
            .FirstOrDefaultAsync(new Spec<Wallet>().Where(w => w.UserId == userId).AsTracking(), cancellationToken);

        if (wallet is not null)
        {
            _unitOfWork.Repository<Wallet>().Update(wallet);
            return wallet;
        }

        wallet = new Wallet
        {
            UserId = userId,
            UpdatedAtUtc = nowUtc
        };
        await _unitOfWork.Repository<Wallet>().AddAsync(wallet, cancellationToken);
        return wallet;
    }

    private static WalletTransactionDto MapDto(WalletTransaction t) => new()
    {
        WalletTransactionId = t.WalletTransactionId,
        Type = t.Type,
        AmountRial = t.AmountRial,
        BalanceAfterRial = t.BalanceAfterRial,
        OrderId = t.OrderId,
        Reference = t.Reference,
        Note = t.Note,
        CreatedAtUtc = t.CreatedAtUtc
    };
}