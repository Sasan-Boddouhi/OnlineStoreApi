namespace Application.Interfaces;

/// <summary>
/// Batch 74 (N11): تولیدکنندهٔ شمارهٔ ترتیبی رسید سفارش از SQL sequence
/// (آغاز از یک واحد بالاتر از بیشترین شناسهٔ موجود).
/// </summary>
public interface IReceiptNumberGenerator
{
    Task<(long SequenceNumber, string ReceiptNumber)> NextAsync(CancellationToken cancellationToken = default);
}
