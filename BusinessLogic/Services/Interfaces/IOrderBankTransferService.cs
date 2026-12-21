using BusinessLogic.DTOs.Order;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 17 (Batch 108/110): ثبت فیش، آپلود تصویر فیش و تأیید پرداخت کارت‌به‌کارت سفارش‌ها.</summary>
public interface IOrderBankTransferService
{
    Task<OrderDto> SubmitReceiptAsync(int orderId, SubmitBankTransferReceiptDto dto, CancellationToken cancellationToken = default);
    Task<OrderDto> UploadReceiptAsync(int orderId, string? reference, Stream content, string fileName, string contentType, long fileLength, CancellationToken cancellationToken = default);
    Task<(Stream Stream, string ContentType, string FileName)> GetReceiptFileAsync(int orderId, CancellationToken cancellationToken = default);
    Task<OrderDto> ConfirmAsync(int orderId, ConfirmBankTransferDto dto, CancellationToken cancellationToken = default);
}