namespace BusinessLogic.DTOs.Order;

/// <summary>Phase 17 (Batch 108): ثبت شماره پیگیری و تصویر فیش کارت‌به‌کارت توسط مشتری.</summary>
public sealed class SubmitBankTransferReceiptDto
{
    public string Reference { get; set; } = string.Empty;
    public string? ReceiptImageUrl { get; set; }
}

/// <summary>Phase 17 (Batch 108): تأیید دریافت واریز بانکی/کارت‌به‌کارت توسط ادمین.</summary>
public sealed class ConfirmBankTransferDto
{
    public string? Note { get; set; }
}