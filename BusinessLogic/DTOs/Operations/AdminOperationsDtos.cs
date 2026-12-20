using Application.Entities;
using System;
using System.Collections.Generic;

namespace BusinessLogic.DTOs.Operations;

/// <summary>Phase 17 (Batch 104): تغییر گروهی قیمت پیشنهادهای فروش (با امکان پیش‌نمایش DryRun).</summary>
public sealed class BulkPriceUpdateRequest
{
    public int? CategoryId { get; set; }
    public int? BrandId { get; set; }
    public int? SellerId { get; set; }
    public IList<int>? ListingIds { get; set; }

    /// <summary>درصد تغییر قیمت (مثلاً +10 برای افزایش ۱۰٪ یا -15 برای کاهش ۱۵٪).</summary>
    public decimal? PercentageDelta { get; set; }

    /// <summary>مبلغ ثابت تغییر قیمت به ریال (مثلاً +50000 یا -20000).</summary>
    public decimal? FixedDeltaRial { get; set; }

    /// <summary>اگر true باشد، CompareAtPriceهای موجود نیز با همان قاعده به‌روز می‌شوند.</summary>
    public bool UpdateCompareAtPrice { get; set; }

    /// <summary>گام گردکردن اختیاری به ریال (مثلاً 1000 برای رندشدن به هزار ریال).</summary>
    public decimal? RoundingStepRial { get; set; }

    /// <summary>اگر true باشد هیچ تغییری ذخیره نمی‌شود و فقط پیش‌نمایش برمی‌گردد.</summary>
    public bool DryRun { get; set; }
}

public sealed class BulkPriceUpdateItemPreview
{
    public int ListingId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string VariantName { get; set; } = string.Empty;
    public decimal OldPrice { get; set; }
    public decimal NewPrice { get; set; }
    public decimal? OldCompareAtPrice { get; set; }
    public decimal? NewCompareAtPrice { get; set; }
}

public sealed class BulkPriceUpdateResult
{
    public bool DryRun { get; set; }
    public int MatchedCount { get; set; }
    public int UpdatedCount { get; set; }
    public IReadOnlyList<BulkPriceUpdateItemPreview> Items { get; set; } = Array.Empty<BulkPriceUpdateItemPreview>();
}

public sealed class BulkStockItemInput
{
    public int ListingId { get; set; }
    public int? WarehouseId { get; set; }
    /// <summary>مقدار تغییر موجودی (مثبت برای افزایش، منفی برای کسر).</summary>
    public decimal DeltaQuantity { get; set; }
}

public sealed class BulkStockUpdateRequest
{
    public IList<BulkStockItemInput> Items { get; set; } = new List<BulkStockItemInput>();
}

public sealed class BulkStockItemResult
{
    public int ListingId { get; set; }
    public decimal AvailableQuantity { get; set; }
}

public sealed class BulkStockUpdateResult
{
    public int UpdatedCount { get; set; }
    public IReadOnlyList<BulkStockItemResult> Items { get; set; } = Array.Empty<BulkStockItemResult>();
}

public sealed class OutboxMessageAdminDto
{
    public long OutboxMessageId { get; set; }
    public string EventType { get; set; } = string.Empty;
    public string MaskedRecipientPhone { get; set; } = string.Empty;
    public OutboxMessageStatus Status { get; set; }
    public int AttemptCount { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime NextAttemptAtUtc { get; set; }
    public DateTime? ProcessedAtUtc { get; set; }
    public string? LastError { get; set; }
}

public sealed class SitemapEntryDto
{
    public string Slug { get; set; } = string.Empty;
    public DateTime LastModifiedUtc { get; set; }
}

/// <summary>Phase 17 (Batch 104): خوراک پویا برای ساخت sitemap.xml در فرانت‌اند (SSR/Next.js).</summary>
public sealed class SitemapFeedDto
{
    public DateTime GeneratedAtUtc { get; set; }
    public IReadOnlyList<SitemapEntryDto> Products { get; set; } = Array.Empty<SitemapEntryDto>();
    public IReadOnlyList<SitemapEntryDto> Categories { get; set; } = Array.Empty<SitemapEntryDto>();
    public IReadOnlyList<SitemapEntryDto> Collections { get; set; } = Array.Empty<SitemapEntryDto>();
    public IReadOnlyList<SitemapEntryDto> Brands { get; set; } = Array.Empty<SitemapEntryDto>();
    public IReadOnlyList<SitemapEntryDto> Pages { get; set; } = Array.Empty<SitemapEntryDto>();
}