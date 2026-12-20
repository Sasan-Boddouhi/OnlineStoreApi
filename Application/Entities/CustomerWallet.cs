using Application.Common.Helpers;
using Application.Exceptions;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>
/// Phase 17 (Batch 105) — کیف پول / اعتبار خرید مشتری (یک رکورد به‌ازای هر کاربر).
/// همهٔ مبالغ ریال کامل‌اند و با <see cref="RowVersion"/> در برابر تراکنش هم‌زمان محافظت می‌شوند.
/// </summary>
[Table("Wallet")]
public class Wallet : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int WalletId { get; set; }

    [Required]
    public int UserId { get; set; }

    [ForeignKey(nameof(UserId))]
    public virtual User User { get; set; } = null!;

    [Column(TypeName = "decimal(18,2)")]
    public decimal BalanceRial { get; private set; }

    public DateTime UpdatedAtUtc { get; set; }

    [Timestamp]
    public byte[] RowVersion { get; set; } = new byte[8];

    public virtual ICollection<WalletTransaction> Transactions { get; set; } = new HashSet<WalletTransaction>();

    public void Credit(decimal amountRial, DateTime nowUtc)
    {
        if (amountRial <= 0m || !RialMoney.IsWhole(amountRial))
            throw new UnprocessableEntityException("مبلغ واریز به کیف پول باید عدد صحیح و مثبت ریال باشد.", "INVALID_WALLET_AMOUNT");

        BalanceRial += amountRial;
        UpdatedAtUtc = nowUtc;
    }

    public void Debit(decimal amountRial, DateTime nowUtc)
    {
        if (amountRial <= 0m || !RialMoney.IsWhole(amountRial))
            throw new UnprocessableEntityException("مبلغ برداشت از کیف پول باید عدد صحیح و مثبت ریال باشد.", "INVALID_WALLET_AMOUNT");

        if (BalanceRial < amountRial)
            throw new ConflictException("موجودی کیف پول کافی نیست.", "INSUFFICIENT_WALLET_BALANCE");

        BalanceRial -= amountRial;
        UpdatedAtUtc = nowUtc;
    }
}

/// <summary>Phase 17 (Batch 105) — ردیف دفترچهٔ تراکنش کیف پول (فقط الحاقی).</summary>
[Table("WalletTransaction")]
public class WalletTransaction
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long WalletTransactionId { get; set; }

    [Required]
    public int WalletId { get; set; }

    [ForeignKey(nameof(WalletId))]
    public virtual Wallet Wallet { get; set; } = null!;

    public WalletTransactionType Type { get; set; }

    /// <summary>مبلغ تراکنش به ریال: مثبت برای واریز، منفی برای برداشت.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal AmountRial { get; set; }

    /// <summary>موجودی کیف پول بلافاصله پس از این تراکنش.</summary>
    [Column(TypeName = "decimal(18,2)")]
    public decimal BalanceAfterRial { get; set; }

    public int? OrderId { get; set; }

    public int? ActorUserId { get; set; }

    [MaxLength(120)]
    public string? Reference { get; set; }

    [MaxLength(500)]
    public string? Note { get; set; }

    [MaxLength(120)]
    public string? DeduplicationKey { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}

public enum WalletTransactionType
{
    AdminCredit = 0,
    AdminDebit = 1,
    OrderPayment = 2,
    OrderCancelRefund = 3,
    ReturnRefund = 4,
    Cashback = 5
}