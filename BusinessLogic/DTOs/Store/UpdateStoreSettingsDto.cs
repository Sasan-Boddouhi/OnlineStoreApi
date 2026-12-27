using Application.Entities;

namespace BusinessLogic.DTOs.Store;

/// <summary>Phase 16 (Batch 94) — بدنهٔ به‌روزرسانی تنظیمات فروشگاه توسط ادمین.</summary>
public sealed class UpdateStoreSettingsDto
{
    public StoreMode StoreMode { get; set; } = StoreMode.Marketplace;
    public string StoreName { get; set; } = string.Empty;
    public string? Tagline { get; set; }
    public string? LogoUrl { get; set; }
    public string? FaviconUrl { get; set; }
    public string? PrimaryColor { get; set; }
    public string? SecondaryColor { get; set; }
    public string? SupportPhone { get; set; }
    public string? SupportEmail { get; set; }
    public string? Address { get; set; }
    public string? EnamadHtml { get; set; }
    public string? SocialLinksJson { get; set; }
    public string? SeoTitle { get; set; }
    public string? SeoDescription { get; set; }
    public decimal? FreeShippingThresholdRial { get; set; }
    public string CurrencyLabel { get; set; } = "ریال";
    public bool EnableCod { get; set; }
    public bool EnableBankTransfer { get; set; }
    public string? BankTransferInstructions { get; set; }
    public bool EnableProxyOrders { get; set; }
}