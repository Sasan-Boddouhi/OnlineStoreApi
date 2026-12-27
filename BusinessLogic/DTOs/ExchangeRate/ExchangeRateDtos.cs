namespace BusinessLogic.DTOs.ExchangeRate;

public sealed class ExchangeRateDto
{
    public string CurrencyCode { get; set; } = string.Empty;
    public string DisplayNameFa { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public decimal MarketRateRial { get; set; }
    public decimal SpreadPercent { get; set; }
    public decimal RoundingStepRial { get; set; }
    public decimal? ManualOverrideRateRial { get; set; }
    public DateTime? ManualOverrideExpiresAtUtc { get; set; }
    public bool IsManualOverrideActive { get; set; }
    public decimal EffectiveRateRial { get; set; }
    public string Source { get; set; } = string.Empty;
    public decimal MinSafeRateRial { get; set; }
    public decimal MaxSafeRateRial { get; set; }
    public bool IsActive { get; set; }
    public bool IsStale { get; set; }
    public DateTime? LastSyncedAtUtc { get; set; }
    public DateTime? LastAttemptAtUtc { get; set; }
    public string? LastSyncError { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class PublicExchangeRateDto
{
    public string CurrencyCode { get; set; } = string.Empty;
    public string DisplayNameFa { get; set; } = string.Empty;
    public string Symbol { get; set; } = string.Empty;
    public decimal EffectiveRateRial { get; set; }
    public string Source { get; set; } = string.Empty;
    public bool IsStale { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class UpdateExchangeRateDto
{
    public decimal? MarketRateRial { get; set; }
    public decimal SpreadPercent { get; set; }
    public decimal RoundingStepRial { get; set; } = 1_000m;
    public decimal? ManualOverrideRateRial { get; set; }
    public DateTime? ManualOverrideExpiresAtUtc { get; set; }
    public decimal MinSafeRateRial { get; set; }
    public decimal MaxSafeRateRial { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class ExchangeRateHistoryDto
{
    public long ExchangeRateHistoryId { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public decimal MarketRateRial { get; set; }
    public decimal EffectiveRateRial { get; set; }
    public decimal SpreadPercent { get; set; }
    public string Source { get; set; } = string.Empty;
    public bool WasManualOverride { get; set; }
    public DateTime RecordedAtUtc { get; set; }
}

public sealed class ExchangeRateRefreshResultDto
{
    public string Provider { get; set; } = string.Empty;
    public int UpdatedCount { get; set; }
    public int SkippedCount { get; set; }
    public string? Warning { get; set; }
    public DateTime CheckedAtUtc { get; set; }
    public List<ExchangeRateDto> Rates { get; set; } = new();
}