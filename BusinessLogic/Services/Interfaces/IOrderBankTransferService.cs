using BusinessLogic.DTOs.Order;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 17 (Batch 108): ثبت فیش و تأیید پرداخت کارت‌به‌کارت سفارش‌ها.</summary>
public interface IOrderBankTransferService
{
    Task<OrderDto> SubmitReceiptAsync(int orderId, SubmitBankTransferReceiptDto dto, CancellationToken cancellationToken = default);
    Task<OrderDto> ConfirmAsync(int orderId, ConfirmBankTransferDto dto, CancellationToken cancellationToken = default);
}