using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Options;
using BusinessLogic.DTOs.ExchangeRate;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Phase 18 (Batch 118) — مدیریت نرخ ارز مؤثر (TRY، USD، EUR → IRR) با محافظت در برابر جهش غیرعادی،
/// اسپرد/گردکردن، نرخ دستی ادمین و تاریخچهٔ کامل.
/// </summary>
public sealed class ExchangeRateService : IExchangeRateService
{
    private const string RatesCacheKey = "fx:rates:public:v1";
    private static readonly TimeSpan RatesCacheTtl = TimeSpan.FromMinutes(1);

    private static readonly (string Code, string NameFa, string Symbol)[] DefaultCurrencies =
    [
        ("TRY", "لیر ترکیه", "₺"),
        ("USD", "دلار آمریکا", "$"),
        ("EUR", "یورو", "€")
    ];

    private readonly IUnitOfWork _unitOfWork;
    private readonly IExchangeRateProvider _provider;
    private readonly ICacheService _cache;
    private readonly ExchangeRateOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ExchangeRateService> _logger;

    private DateTime UtcNow => _timeProvider.GetUtcNow().UtcDateTime;

    public ExchangeRateService(
        IUnitOfWork unitOfWork,
        IExchangeRateProvider provider,
        ICacheService cache,
        IOptions<ExchangeRateOptions> options,
        TimeProvider timeProvider,
        ILogger<ExchangeRateService> logger)
    {
        _unitOfWork = unitOfWork;
        _provider = provider;
        _cache = cache;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<IReadOnlyList<PublicExchangeRateDto>> GetPublicRatesAsync(CancellationToken cancellationToken = default)
    {
        var cached = await _cache.GetAsync<List<PublicExchangeRateDto>>(RatesCacheKey, cancellationToken);
        if (cached is not null)
            return cached;

        await EnsureDefaultCurrenciesAsync(cancellationToken);
        var now = UtcNow;
        var rows = await _unitOfWork.Repository<ExchangeRate>()
            .ListAsync(new Spec<ExchangeRate>().Where(r => r.IsActive).OrderBy(r => r.CurrencyCode), cancellationToken);

        var result = rows
            .Select(r =>
            {
                var effective = r.ComputeEffectiveRate(now);
                return new PublicExchangeRateDto
                {
                    CurrencyCode = r.CurrencyCode,
                    DisplayNameFa = r.DisplayNameFa,
                    Symbol = r.Symbol,
                    EffectiveRateRial = effective,
                    Source = IsOverrideActive(r, now) ? "ManualOverride" : r.Source,
                    IsStale = IsStale(r, now),
                    UpdatedAtUtc = r.UpdatedAtUtc
                };
            })
            .ToList();

        await _cache.SetAsync(RatesCacheKey, result, RatesCacheTtl, cancellationToken);
        return result;
    }

    public async Task<IReadOnlyList<ExchangeRateDto>> GetAllAdminAsync(CancellationToken cancellationToken = default)
    {
        await EnsureDefaultCurrenciesAsync(cancellationToken);
        var now = UtcNow;
        var rows = await _unitOfWork.Repository<ExchangeRate>()
            .ListAsync(new Spec<ExchangeRate>().OrderBy(r => r.CurrencyCode), cancellationToken);

        return rows.Select(r => MapAdminDto(r, now)).ToList();
    }

    public async Task<ExchangeRateDto> GetEffectiveRateAsync(string currencyCode, CancellationToken cancellationToken = default)
    {
        var code = NormalizeCode(currencyCode);
        await EnsureDefaultCurrenciesAsync(cancellationToken);

        var rate = await _unitOfWork.Repository<ExchangeRate>()
            .FirstOrDefaultAsync(new Spec<ExchangeRate>().Where(r => r.CurrencyCode == code), cancellationToken)
            ?? throw new NotFoundException($"ارز «{code}» یافت نشد.", ErrorCodes.ExchangeRateUnavailable.Code);

        var now = UtcNow;
        var dto = MapAdminDto(rate, now);
        if (!rate.IsActive || dto.EffectiveRateRial <= 0m)
            throw new ConflictException($"نرخ فعال برای ارز «{code}» هنوز تنظیم نشده است.", ErrorCodes.ExchangeRateUnavailable.Code);

        return dto;
    }

    public async Task<ExchangeRateDto> UpdateAsync(string currencyCode, UpdateExchangeRateDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        var code = NormalizeCode(currencyCode);
        await EnsureDefaultCurrenciesAsync(cancellationToken);

        if (dto.SpreadPercent < -10m || dto.SpreadPercent > 50m)
            throw new UnprocessableEntityException("اسپرد باید بین -۱۰ تا +۵۰ درصد باشد.", ErrorCodes.ExchangeRateInvalid.Code);

        if (dto.RoundingStepRial < 1m)
            throw new UnprocessableEntityException("گام گردکردن نرخ باید حداقل ۱ ریال باشد.", ErrorCodes.ExchangeRateInvalid.Code);

        if (dto.MarketRateRial is < 0m)
            throw new UnprocessableEntityException("نرخ بازار نمی‌تواند منفی باشد.", ErrorCodes.ExchangeRateInvalid.Code);

        if (dto.ManualOverrideRateRial is <= 0m)
            throw new UnprocessableEntityException("نرخ دستی باید بزرگ‌تر از صفر یا خالی باشد.", ErrorCodes.ExchangeRateInvalid.Code);

        if (dto.MinSafeRateRial < 0m || dto.MaxSafeRateRial < 0m
            || (dto.MaxSafeRateRial > 0m && dto.MinSafeRateRial > dto.MaxSafeRateRial))
        {
            throw new UnprocessableEntityException("بازهٔ ایمنی نرخ ارز نامعتبر است.", ErrorCodes.ExchangeRateInvalid.Code);
        }

        var rate = await _unitOfWork.Repository<ExchangeRate>()
            .FirstOrDefaultAsync(new Spec<ExchangeRate>().Where(r => r.CurrencyCode == code).AsTracking(), cancellationToken)
            ?? throw new NotFoundException($"ارز «{code}» یافت نشد.", ErrorCodes.ExchangeRateUnavailable.Code);

        var now = UtcNow;
        if (dto.MarketRateRial.HasValue)
        {
            rate.MarketRateRial = decimal.Round(dto.MarketRateRial.Value, 0, MidpointRounding.AwayFromZero);
            rate.Source = "Manual";
            rate.LastSyncedAtUtc = now;
            rate.LastSyncError = null;
        }

        rate.SpreadPercent = dto.SpreadPercent;
        rate.RoundingStepRial = decimal.Round(dto.RoundingStepRial, 0, MidpointRounding.AwayFromZero);
        rate.ManualOverrideRateRial = dto.ManualOverrideRateRial.HasValue
            ? decimal.Round(dto.ManualOverrideRateRial.Value, 0, MidpointRounding.AwayFromZero)
            : null;
        rate.ManualOverrideExpiresAtUtc = dto.ManualOverrideExpiresAtUtc?.ToUniversalTime();
        rate.MinSafeRateRial = decimal.Round(dto.MinSafeRateRial, 0, MidpointRounding.AwayFromZero);
        rate.MaxSafeRateRial = decimal.Round(dto.MaxSafeRateRial, 0, MidpointRounding.AwayFromZero);
        rate.IsActive = dto.IsActive;
        rate.Recalculate(now);

        _unitOfWork.Repository<ExchangeRate>().Update(rate);
        await _unitOfWork.Repository<ExchangeRateHistory>().AddAsync(new ExchangeRateHistory
        {
            CurrencyCode = rate.CurrencyCode,
            MarketRateRial = rate.MarketRateRial,
            EffectiveRateRial = rate.EffectiveRateRial,
            SpreadPercent = rate.SpreadPercent,
            Source = IsOverrideActive(rate, now) ? "ManualOverride" : rate.Source,
            WasManualOverride = IsOverrideActive(rate, now),
            RecordedAtUtc = now
        }, cancellationToken);

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("تغییرات هم‌زمان روی نرخ ارز رخ داده است. لطفاً دوباره تلاش کنید.", ErrorCodes.ConcurrencyConflict.Code);
        }

        await _cache.RemoveAsync(RatesCacheKey, cancellationToken);
        return MapAdminDto(rate, now);
    }

    public async Task<IReadOnlyList<ExchangeRateHistoryDto>> GetHistoryAsync(string currencyCode, int limit = 100, CancellationToken cancellationToken = default)
    {
        var code = NormalizeCode(currencyCode);
        limit = Math.Clamp(limit <= 0 ? 100 : limit, 1, 500);

        var rows = await _unitOfWork.Repository<ExchangeRateHistory>()
            .Query()
            .AsNoTracking()
            .Where(h => h.CurrencyCode == code)
            .OrderByDescending(h => h.RecordedAtUtc)
            .ThenByDescending(h => h.ExchangeRateHistoryId)
            .Take(limit)
            .ToListAsync(cancellationToken);

        return rows.Select(h => new ExchangeRateHistoryDto
        {
            ExchangeRateHistoryId = h.ExchangeRateHistoryId,
            CurrencyCode = h.CurrencyCode,
            MarketRateRial = h.MarketRateRial,
            EffectiveRateRial = h.EffectiveRateRial,
            SpreadPercent = h.SpreadPercent,
            Source = h.Source,
            WasManualOverride = h.WasManualOverride,
            RecordedAtUtc = h.RecordedAtUtc
        }).ToList();
    }

    public async Task<ExchangeRateRefreshResultDto> RefreshFromProviderAsync(CancellationToken cancellationToken = default)
    {
        await EnsureDefaultCurrenciesAsync(cancellationToken);
        var now = UtcNow;
        var rows = await _unitOfWork.Repository<ExchangeRate>()
            .ListAsync(new Spec<ExchangeRate>().Where(r => r.IsActive).OrderBy(r => r.CurrencyCode).AsTracking(), cancellationToken);

        var result = new ExchangeRateRefreshResultDto
        {
            Provider = _provider.ProviderName,
            CheckedAtUtc = now
        };

        if (string.Equals(_provider.ProviderName, "Manual", StringComparison.OrdinalIgnoreCase))
        {
            result.SkippedCount = rows.Count;
            result.Warning = "ارائه‌دهنده روی حالت دستی (Manual) قرار دارد؛ برای دریافت خودکار، ExchangeRates:Provider را تنظیم کنید.";
            result.Rates = rows.Select(r => MapAdminDto(r, now)).ToList();
            return result;
        }

        IReadOnlyDictionary<string, decimal> fetched;
        try
        {
            fetched = await _provider.FetchMarketRatesRialAsync(rows.Select(r => r.CurrencyCode).ToList(), cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Exchange rate refresh failed from provider {Provider}. Keeping last known good rates.", _provider.ProviderName);
            foreach (var row in rows)
            {
                row.LastAttemptAtUtc = now;
                row.LastSyncError = ex.Message.Length > 280 ? ex.Message[..280] : ex.Message;
                _unitOfWork.Repository<ExchangeRate>().Update(row);
            }

            await _unitOfWork.SaveChangesAsync(cancellationToken);
            result.SkippedCount = rows.Count;
            result.Warning = "دریافت نرخ زنده ناموفق بود؛ آخرین نرخ معتبر قبلی حفظ شد.";
            result.Rates = rows.Select(r => MapAdminDto(r, now)).ToList();
            return result;
        }

        var updated = 0;
        var skipped = 0;
        var maxJump = _options.MaxChangePercentPerRefresh > 0m ? _options.MaxChangePercentPerRefresh : 20m;

        foreach (var row in rows)
        {
            row.LastAttemptAtUtc = now;

            if (!fetched.TryGetValue(row.CurrencyCode, out var rawRate) || rawRate <= 0m)
            {
                skipped++;
                row.LastSyncError = "نرخ این ارز در پاسخ سرویس‌دهنده یافت نشد.";
                _unitOfWork.Repository<ExchangeRate>().Update(row);
                continue;
            }

            var roundedMarket = decimal.Ceiling(rawRate);

            // محافظت در برابر دادهٔ خراب/سقف و کف ایمنی
            if ((row.MinSafeRateRial > 0m && roundedMarket < row.MinSafeRateRial)
                || (row.MaxSafeRateRial > 0m && roundedMarket > row.MaxSafeRateRial))
            {
                skipped++;
                row.LastSyncError = $"نرخ دریافتی ({roundedMarket:N0}) خارج از بازهٔ ایمنی مجاز است.";
                _unitOfWork.Repository<ExchangeRate>().Update(row);
                _logger.LogWarning("Rejected out-of-bounds FX rate {Rate} for {Currency}.", roundedMarket, row.CurrencyCode);
                continue;
            }

            // محافظت در برابر جهش ناگهانی غیرعادی (circuit-breaker)
            if (row.MarketRateRial > 0m)
            {
                var changePct = Math.Abs((roundedMarket - row.MarketRateRial) / row.MarketRateRial * 100m);
                if (changePct > maxJump)
                {
                    skipped++;
                    row.LastSyncError = $"جهش غیرعادی {changePct:F1}% رد شد (سقف مجاز {maxJump:F1}%).";
                    _unitOfWork.Repository<ExchangeRate>().Update(row);
                    _logger.LogWarning(
                        "Rejected abnormal FX jump {ChangePct:F1}% for {Currency}: {Old} -> {New}.",
                        changePct, row.CurrencyCode, row.MarketRateRial, roundedMarket);
                    continue;
                }
            }

            var previousEffective = row.EffectiveRateRial;
            row.MarketRateRial = roundedMarket;
            row.Source = _provider.ProviderName;
            row.LastSyncedAtUtc = now;
            row.LastSyncError = null;
            row.Recalculate(now);
            _unitOfWork.Repository<ExchangeRate>().Update(row);

            if (row.EffectiveRateRial != previousEffective || updated == 0)
            {
                await _unitOfWork.Repository<ExchangeRateHistory>().AddAsync(new ExchangeRateHistory
                {
                    CurrencyCode = row.CurrencyCode,
                    MarketRateRial = row.MarketRateRial,
                    EffectiveRateRial = row.EffectiveRateRial,
                    SpreadPercent = row.SpreadPercent,
                    Source = row.Source,
                    WasManualOverride = IsOverrideActive(row, now),
                    RecordedAtUtc = now
                }, cancellationToken);
            }

            updated++;
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await _cache.RemoveAsync(RatesCacheKey, cancellationToken);

        result.UpdatedCount = updated;
        result.SkippedCount = skipped;
        result.Rates = rows.Select(r => MapAdminDto(r, now)).ToList();
        return result;
    }

    private async Task EnsureDefaultCurrenciesAsync(CancellationToken cancellationToken)
    {
        var existing = await _unitOfWork.Repository<ExchangeRate>()
            .Query()
            .AsNoTracking()
            .Select(r => r.CurrencyCode)
            .ToListAsync(cancellationToken);

        var missing = DefaultCurrencies.Where(c => !existing.Contains(c.Code, StringComparer.OrdinalIgnoreCase)).ToList();
        if (missing.Count == 0)
            return;

        var now = UtcNow;
        foreach (var (code, nameFa, symbol) in missing)
        {
            var seedMarket = _options.SeedMarketRatesRial.TryGetValue(code, out var s) && s > 0m ? s : 0m;
            var entity = new ExchangeRate
            {
                CurrencyCode = code,
                DisplayNameFa = nameFa,
                Symbol = symbol,
                MarketRateRial = decimal.Round(seedMarket, 0, MidpointRounding.AwayFromZero),
                SpreadPercent = 2.0m,
                RoundingStepRial = 1_000m,
                Source = "Manual",
                IsActive = true,
                LastSyncedAtUtc = seedMarket > 0m ? now : null,
                UpdatedAtUtc = now
            };
            entity.Recalculate(now);
            await _unitOfWork.Repository<ExchangeRate>().AddAsync(entity, cancellationToken);
        }

        try
        {
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // درخواست هم‌زمان ردیف‌های پیش‌فرض را ساخته است.
        }
    }

    private static bool IsOverrideActive(ExchangeRate rate, DateTime nowUtc)
        => rate.ManualOverrideRateRial is > 0m
           && (!rate.ManualOverrideExpiresAtUtc.HasValue || rate.ManualOverrideExpiresAtUtc.Value > nowUtc);

    private bool IsStale(ExchangeRate rate, DateTime nowUtc)
    {
        if (IsOverrideActive(rate, nowUtc))
            return false;

        if (!rate.LastSyncedAtUtc.HasValue)
            return true;

        var threshold = _options.StaleAfterMinutes > 0 ? _options.StaleAfterMinutes : 30;
        return nowUtc - rate.LastSyncedAtUtc.Value > TimeSpan.FromMinutes(threshold);
    }

    private ExchangeRateDto MapAdminDto(ExchangeRate rate, DateTime nowUtc) => new()
    {
        CurrencyCode = rate.CurrencyCode,
        DisplayNameFa = rate.DisplayNameFa,
        Symbol = rate.Symbol,
        MarketRateRial = rate.MarketRateRial,
        SpreadPercent = rate.SpreadPercent,
        RoundingStepRial = rate.RoundingStepRial,
        ManualOverrideRateRial = rate.ManualOverrideRateRial,
        ManualOverrideExpiresAtUtc = rate.ManualOverrideExpiresAtUtc,
        IsManualOverrideActive = IsOverrideActive(rate, nowUtc),
        EffectiveRateRial = rate.ComputeEffectiveRate(nowUtc),
        Source = rate.Source,
        MinSafeRateRial = rate.MinSafeRateRial,
        MaxSafeRateRial = rate.MaxSafeRateRial,
        IsActive = rate.IsActive,
        IsStale = IsStale(rate, nowUtc),
        LastSyncedAtUtc = rate.LastSyncedAtUtc,
        LastAttemptAtUtc = rate.LastAttemptAtUtc,
        LastSyncError = rate.LastSyncError,
        UpdatedAtUtc = rate.UpdatedAtUtc
    };

    private static string NormalizeCode(string currencyCode)
    {
        if (string.IsNullOrWhiteSpace(currencyCode))
            throw new UnprocessableEntityException("کد ارز الزامی است.", ErrorCodes.ExchangeRateInvalid.Code);
        return currencyCode.Trim().ToUpperInvariant();
    }
}