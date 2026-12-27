using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Seller;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 65 — نمای خودِ فروشنده. مالکیت داده از هویت درخواست می‌آید (نه از مسیر)، تا هیچ فروشنده‌ای
/// نتواند سفارش/بدهی/صورت‌حساب دیگری را بخواند.
/// </summary>
public sealed class SellerMeService : ISellerMeService
{
    private const int MaxPageSize = 100;

    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;
    private readonly ISellerPayoutService _sellerPayoutService;
    private readonly TimeProvider _timeProvider;

    public SellerMeService(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        ISellerPayoutService sellerPayoutService,
        TimeProvider timeProvider)
    {
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _sellerPayoutService = sellerPayoutService;
        _timeProvider = timeProvider;
    }

    public async Task<PagedResult<SellerOrderDto>> GetOrdersAsync(
        OrderStatus? status,
        DateTime? fromUtc,
        DateTime? toUtc,
        string? orderNumber,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var seller = await RequireSellerAsync(cancellationToken);
        (pageNumber, pageSize) = NormalizePaging(pageNumber, pageSize);

        var from = fromUtc?.ToUniversalTime();
        var to = toUtc?.ToUniversalTime();
        EnsureValidRange(from, to);

        var spec = new Spec<OrderSellerGroup>()
            .Where(g => g.SellerId == seller.SellerId)
            .Include(g => g.Order);

        if (status.HasValue)
            spec.Where(g => g.Order.Status == status.Value);
        if (from.HasValue)
            spec.Where(g => g.Order.OrderDate >= from.Value);
        if (to.HasValue)
            spec.Where(g => g.Order.OrderDate <= to.Value);
        if (!string.IsNullOrWhiteSpace(orderNumber))
        {
            var number = orderNumber.Trim();
            spec.Where(g => g.Order.OrderNumber == number);
        }

        spec.OrderByDescending(g => g.Order.OrderDate)
            .ThenByDescending(g => g.OrderSellerGroupId);

        var repository = _unitOfWork.Repository<OrderSellerGroup>();
        var total = await repository.CountAsync(spec, cancellationToken);
        var groups = await repository.ListAsync(
            spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

        // OrderSellerGroup خودش مجموعهٔ اقلام ندارد؛ شمارش در یک کوئری جدا برای همین صفحه.
        var groupIds = groups.Select(g => g.OrderSellerGroupId).ToList();
        var itemCounts = groupIds.Count == 0
            ? new Dictionary<int, int>()
            : (await _unitOfWork.Repository<OrderItem>()
                    .ListAsync(
                        new Spec<OrderItem>()
                            .Where(i => i.OrderSellerGroupId != null && groupIds.Contains(i.OrderSellerGroupId.Value)),
                        cancellationToken))
                .GroupBy(i => i.OrderSellerGroupId!.Value)
                .ToDictionary(g => g.Key, g => g.Count());

        return new PagedResult<SellerOrderDto>
        {
            Items = groups.Select(g => MapOrder(g, itemCounts.GetValueOrDefault(g.OrderSellerGroupId))).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    public async Task<PagedResult<SellerDebtDto>> GetDebtsAsync(
        bool? settled,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        var seller = await RequireSellerAsync(cancellationToken);
        (pageNumber, pageSize) = NormalizePaging(pageNumber, pageSize);

        var spec = new Spec<SellerDebt>().Where(d => d.SellerId == seller.SellerId);
        if (settled.HasValue)
            spec.Where(d => d.IsSettled == settled.Value);

        spec.OrderByDescending(d => d.CreatedAtUtc)
            .ThenByDescending(d => d.SellerDebtId);

        var repository = _unitOfWork.Repository<SellerDebt>();
        var total = await repository.CountAsync(spec, cancellationToken);
        var debts = await repository.ListAsync(
            spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

        return new PagedResult<SellerDebtDto>
        {
            Items = debts.Select(MapDebt).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    public async Task<SellerStatementDto> GetStatementAsync(
        DateTime? fromUtc,
        DateTime? toUtc,
        CancellationToken cancellationToken = default)
    {
        var seller = await RequireSellerAsync(cancellationToken);
        var now = _timeProvider.GetUtcNow().UtcDateTime;

        var from = fromUtc?.ToUniversalTime();
        var to = (toUtc?.ToUniversalTime()) ?? now;
        EnsureValidRange(from, to);

        var delivered = await _unitOfWork.Repository<OrderSellerGroup>()
            .ListAsync(
                new Spec<OrderSellerGroup>()
                    .Where(g => g.SellerId == seller.SellerId
                                && g.DeliveredAt != null
                                && g.Status != SellerGroupStatus.Returned)
                    .Where(g => from == null || g.DeliveredAt >= from)
                    .Where(g => g.DeliveredAt <= to),
                cancellationToken);

        var paidPayouts = await _unitOfWork.Repository<SellerPayout>()
            .ListAsync(
                new Spec<SellerPayout>()
                    .Where(p => p.SellerId == seller.SellerId
                                && p.Status == PayoutStatus.Paid
                                && p.PaidAt != null)
                    .Where(p => from == null || p.PaidAt >= from)
                    .Where(p => p.PaidAt <= to),
                cancellationToken);

        // Phase 17 (Batch 114): خواندن کامل تمام صفحات تسویه برای جلوگیری از برش بی‌صدای بیش از ۱۰۰ تسویه.
        var payoutPage = new List<BusinessLogic.DTOs.Payout.SellerPayoutDto>();
        var currentPage = 1;
        while (true)
        {
            var page = await _sellerPayoutService.GetMyPayoutsAsync(currentPage, 100, cancellationToken);
            payoutPage.AddRange(page.Items);
            if (page.Items.Count == 0 || payoutPage.Count >= page.TotalCount || !page.HasNext)
                break;
            currentPage++;
        }

        var pendingPayoutDtos = payoutPage
            .Where(p => p.Status == PayoutStatus.Pending)
            .ToList();

        bool InRange(DateTime? at) =>
            at.HasValue && (from == null || at.Value >= from) && at.Value <= to;

        var statementPayouts = payoutPage
            .Where(p => p.Status switch
            {
                // پرداخت‌شده‌ها فقط اگر در بازه پرداخت شده باشند؛ در انتظارها وضعیت لحظهٔ جاری‌اند
                // و تاریخ نگه‌داشتشان ممکن است آینده باشد، پس همیشه نمایش داده می‌شوند.
                PayoutStatus.Paid => InRange(p.PaidAt),
                PayoutStatus.Pending => true,
                _ => false
            })
            .ToList();

        var createdDebts = await _unitOfWork.Repository<SellerDebt>()
            .ListAsync(
                new Spec<SellerDebt>()
                    .Where(d => d.SellerId == seller.SellerId)
                    .Where(d => from == null || d.CreatedAtUtc >= from)
                    .Where(d => d.CreatedAtUtc <= to),
                cancellationToken);

        var openDebts = await _unitOfWork.Repository<SellerDebt>()
            .ListAsync(
                new Spec<SellerDebt>()
                    .Where(d => d.SellerId == seller.SellerId && !d.IsSettled),
                cancellationToken);

        return new SellerStatementDto
        {
            SellerId = seller.SellerId,
            FromUtc = from,
            ToUtc = to,
            GeneratedAtUtc = now,
            GrossSales = delivered.Sum(g => g.SubTotal),
            Commission = delivered.Sum(g => g.CommissionAmount),
            ShippingCredited = delivered.Sum(g => g.ShippingAmount),
            SellerEarnings = delivered.Sum(g => g.SellerPayable),
            DeliveredOrders = delivered.Count,
            PayoutsPaid = paidPayouts.Sum(p => p.NetAmount),
            PaidPayouts = paidPayouts.Count,
            PendingPayouts = pendingPayoutDtos.Sum(p => p.Amount),
            PendingPayoutsNet = pendingPayoutDtos.Sum(p => p.NetAmount),
            PendingPayoutDebtOffset = pendingPayoutDtos.Sum(p => p.DebtOffsetAmount),
            Payouts = statementPayouts,
            DebtsCreated = createdDebts.Sum(d => d.OriginalAmount),
            OpenDebt = openDebts.Sum(d => d.RemainingAmount)
        };
    }

    private async Task<Seller> RequireSellerAsync(CancellationToken cancellationToken)
    {
        var userId = _currentUser.TryGetCurrentUserId()
            ?? throw new UnauthorizedException("برای این عملیات باید وارد حساب کاربری شوید.", "UNAUTHENTICATED");

        return await _unitOfWork.Repository<Seller>()
                   .FirstOrDefaultAsync(new Spec<Seller>().Where(s => s.UserId == userId), cancellationToken)
               ?? throw new ForbiddenException("کاربر جاری فروشنده نیست.", "NOT_A_SELLER");
    }

    private static SellerOrderDto MapOrder(OrderSellerGroup group, int itemCount) => new()
    {
        OrderId = group.OrderId,
        OrderNumber = group.Order?.OrderNumber ?? string.Empty,
        OrderDate = group.Order?.OrderDate ?? default,
        OrderStatus = group.Order?.Status ?? OrderStatus.Pending,
        OrderSellerGroupId = group.OrderSellerGroupId,
        GroupStatus = group.Status,
        SubTotal = group.SubTotal,
        CommissionAmount = group.CommissionAmount,
        ShippingAmount = group.ShippingAmount,
        SellerPayable = group.SellerPayable,
        ItemCount = itemCount,
        CarrierName = group.CarrierName,
        TrackingNumber = group.TrackingNumber,
        ShippedAtUtc = group.ShippedAtUtc,
        DeliveredAtUtc = group.DeliveredAt
    };

    private static SellerDebtDto MapDebt(SellerDebt debt) => new()
    {
        SellerDebtId = debt.SellerDebtId,
        OriginalAmount = debt.OriginalAmount,
        SettledAmount = debt.SettledAmount,
        RemainingAmount = debt.RemainingAmount,
        IsSettled = debt.IsSettled,
        SettledAtUtc = debt.SettledAtUtc,
        CreatedAtUtc = debt.CreatedAtUtc,
        Reason = debt.Reason,
        OrderSellerGroupId = debt.OrderSellerGroupId
    };

    private static (int PageNumber, int PageSize) NormalizePaging(int pageNumber, int pageSize)
        => (Math.Max(1, pageNumber), Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, MaxPageSize));

    private static void EnsureValidRange(DateTime? from, DateTime? to)
    {
        if (from.HasValue && to.HasValue && from.Value > to.Value)
            throw new UnprocessableEntityException("بازهٔ تاریخ نامعتبر است؛ ابتدا باید پیش از پایان باشد.", "VALIDATION_ERROR");
    }
}