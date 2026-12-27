namespace BusinessLogic.DTOs.Return
{
    /// <summary>Batch 64 — تأیید برگشت واقعی پول مرجوعی در بانک (فقط ادمین).</summary>
    public class ConfirmReturnRefundDto
    {
        public string BankReference { get; set; } = string.Empty;
        public DateTime? RefundedAtUtc { get; set; }
        public string? Note { get; set; }
    }
}