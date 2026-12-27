using BusinessLogic.DTOs.Order;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 17 (Batch 105): خواندن خط زمانی وضعیت سفارش با کنترل مالکیت.</summary>
public interface IOrderTimelineService
{
    Task<IReadOnlyList<OrderStatusHistoryDto>> GetTimelineAsync(int orderId, CancellationToken cancellationToken = default);
}