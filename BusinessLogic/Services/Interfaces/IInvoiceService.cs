using BusinessLogic.DTOs.Invoice;

namespace BusinessLogic.Services.Interfaces
{
    public interface IInvoiceService
    {
        Task<OrderReceiptDto> CreateInvoiceAsync(int orderId, decimal taxAmount = 0, decimal discountAmount = 0, CancellationToken cancellationToken = default);
        Task<OrderReceiptDto?> GetByIdAsync(int invoiceId, CancellationToken cancellationToken = default);
        Task<OrderReceiptDto?> GetByOrderAsync(int orderId, CancellationToken cancellationToken = default);
        Task<OrderReceiptDto?> GetOrderReceiptAsync(int orderId, CancellationToken cancellationToken = default);
        Task<IEnumerable<OrderReceiptDto>> GetMyInvoicesAsync(CancellationToken cancellationToken = default);
        Task<OrderReceiptDto> MarkAsPaidAsync(int invoiceId, CancellationToken cancellationToken = default);
    }
}
