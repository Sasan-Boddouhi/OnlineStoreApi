namespace BusinessLogic.DTOs.Engagement;

public sealed class WishlistItemDto
{
    public int WishlistItemId { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductSlug { get; set; } = string.Empty;
    public string? PrimaryImageUrl { get; set; }
    public decimal? MinPrice { get; set; }
    public bool InStock { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class CreateStockAlertDto
{
    /// <summary>اختیاری برای کاربر لاگین‌شده (از شمارهٔ حساب استفاده می‌شود)؛ الزامی برای کاربر مهمان.</summary>
    public string? PhoneNumber { get; set; }
}

public sealed class StockAlertSubscriptionDto
{
    public int StockAlertSubscriptionId { get; set; }
    public int VariantId { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string? VariantName { get; set; }
    public string MaskedPhoneNumber { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? NotifiedAtUtc { get; set; }
}