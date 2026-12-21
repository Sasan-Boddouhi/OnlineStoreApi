namespace BusinessLogic.DTOs.Finance;

/// <summary>Batch 51 (FIN-07): یک خط دفتر مالی.</summary>
public class LedgerLineDto
{
    public string Account { get; set; } = null!;
    public int? SellerId { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
}

/// <summary>Batch 51: سرِ یک سند (رویداد) دفتر با خطوطش.</summary>
public class LedgerTransactionDto
{
    public int LedgerTransactionId { get; set; }
    public string Kind { get; set; } = null!;
    public DateTime OccurredAtUtc { get; set; }
    public int? OrderId { get; set; }
    public int? PaymentId { get; set; }
    public int? SellerPayoutId { get; set; }
    public int? SellerDebtId { get; set; }
    public int? OrderSellerGroupId { get; set; }
    public int? SellerId { get; set; }
    public int? ReturnRequestId { get; set; }
    public string? Description { get; set; }
    public IReadOnlyList<LedgerLineDto> Lines { get; set; } = Array.Empty<LedgerLineDto>();
}

/// <summary>Batch 51: یک سطر تراز آزمایشی برای یک حساب (و در صورت لزوم یک فروشنده).</summary>
public class TrialBalanceRowDto
{
    public string Account { get; set; } = null!;
    public int? SellerId { get; set; }
    public decimal DebitTotal { get; set; }
    public decimal CreditTotal { get; set; }
    public decimal Balance { get; set; }
}

/// <summary>Batch 51: تراز آزمایشی؛ جمع بدهکار و بستانکار کل باید برابر باشد.</summary>
public class TrialBalanceDto
{
    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
    public IReadOnlyList<TrialBalanceRowDto> Rows { get; set; } = Array.Empty<TrialBalanceRowDto>();
    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }
}