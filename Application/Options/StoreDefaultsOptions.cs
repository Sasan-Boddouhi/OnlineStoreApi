using Application.Entities;

namespace Application.Options;

/// <summary>
/// Phase 16 (Batch 94) — مقادیر پیش‌فرض اولیهٔ فروشگاه هنگام استقرار تازه (White-Label).
/// فقط وقتی ردیف <see cref="StoreSettings"/> در دیتابیس وجود نداشته باشد استفاده می‌شود.
/// </summary>
public sealed class StoreDefaultsOptions
{
    public const string SectionName = "StoreDefaults";

    public StoreMode InitialStoreMode { get; set; } = StoreMode.Marketplace;
    public string StoreName { get; set; } = "فروشگاه آنلاین";
    public string CurrencyLabel { get; set; } = "ریال";
}