namespace BusinessLogic.DTOs.Payment;

/// <summary>بدنهٔ درخواست شروع پرداخت.</summary>
public class InitiatePaymentRequest
{
    public int OrderId { get; set; }
    public string? IdempotencyKey { get; set; }

    /// <summary>Batch 56 (N17): نوع کلاینت برای انتخاب آدرس بازگشت: web، android یا ios. خالی = همان CallbackUrl.</summary>
    public string? ReturnTarget { get; set; }
}
