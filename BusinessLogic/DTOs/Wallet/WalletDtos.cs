using Application.Entities;
using BusinessLogic.DTOs.Shared;
using System;

namespace BusinessLogic.DTOs.Wallet;

/// <summary>Phase 17 (Batch 105): خلاصهٔ کیف پول و تراکنش‌های صفحه‌بندی‌شدهٔ کاربر.</summary>
public sealed class WalletSummaryDto
{
    public int UserId { get; set; }
    public decimal BalanceRial { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public PagedResult<WalletTransactionDto> Transactions { get; set; } = new();
}

/// <summary>Phase 17 (Batch 105): یک ردیف تراکنش کیف پول.</summary>
public sealed class WalletTransactionDto
{
    public long WalletTransactionId { get; set; }
    public WalletTransactionType Type { get; set; }
    public decimal AmountRial { get; set; }
    public decimal BalanceAfterRial { get; set; }
    public int? OrderId { get; set; }
    public string? Reference { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

/// <summary>Phase 17 (Batch 105): درخواست شارژ یا کسر دستی کیف پول توسط ادمین.</summary>
public sealed class AdjustWalletRequest
{
    /// <summary>مبلغ مثبت برای شارژ/کش‌بک، یا منفی برای کسر دستی (ریال کامل).</summary>
    public decimal AmountRial { get; set; }

    /// <summary>اگر true و مبلغ مثبت باشد با نوع Cashback ثبت می‌شود؛ در غیر این صورت AdminCredit/AdminDebit.</summary>
    public bool IsCashback { get; set; }

    public string? Reference { get; set; }
    public string? Note { get; set; }

    /// <summary>کلید یکتایی اختیاری برای جلوگیری از شارژ/کسر تکراری.</summary>
    public string? DeduplicationKey { get; set; }
}