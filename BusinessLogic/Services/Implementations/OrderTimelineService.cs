using Application.Common.Constants;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Order;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Implementations;

/// <summary>Phase 17 (Batch 105): پیاده‌سازی خط زمانی وضعیت سفارش.</summary>
public sealed class OrderTimelineService : IOrderTimelineService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;

    public OrderTimelineService(IUnitOfWork unitOfWork, ICurrentUserService currentUser)
    {
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
    }

    public async Task<IReadOnlyList<OrderStatusHistoryDto>> GetTimelineAsync(int orderId, CancellationToken cancellationToken = default)
    {
        var canReadAll = await _currentUser.HasPermissionAsync(PermissionCodes.OrdersRead, cancellationToken);
        var order = await _unitOfWork.Repository<Order>()
            .Query()
            .AsNoTracking()
            .Include(o => o.Customer)
            .FirstOrDefaultAsync(o => o.OrderId == orderId, cancellationToken);

        if (order is null)
            throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");

        if (!canReadAll)
        {
            var userId = _currentUser.TryGetCurrentUserId();
            if (userId is null || order.Customer?.UserId != userId.Value)
                throw new NotFoundException("سفارش یافت نشد.", "ORDER_NOT_FOUND");
        }

        var entries = await _unitOfWork.Repository<OrderStatusHistory>()
            .Query()
            .AsNoTracking()
            .Where(h => h.OrderId == orderId)
            .OrderBy(h => h.ChangedAtUtc)
            .ThenBy(h => h.OrderStatusHistoryId)
            .Select(h => new OrderStatusHistoryDto
            {
                OrderStatusHistoryId = h.OrderStatusHistoryId,
                OrderId = h.OrderId,
                FromStatus = h.FromStatus,
                ToStatus = h.ToStatus,
                Note = h.Note,
                ChangedAtUtc = h.ChangedAtUtc
            })
            .ToListAsync(cancellationToken);

        return entries;
    }
}