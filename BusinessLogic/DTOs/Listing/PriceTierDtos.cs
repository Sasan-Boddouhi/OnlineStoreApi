using System.Collections.Generic;

namespace BusinessLogic.DTOs.Listing;

/// <summary>Phase 17 (Batch 103): پلکان قیمت عمده‌فروشی برای یک پیشنهاد فروش.</summary>
public sealed class PriceTierDto
{
    public int SellerProductPriceTierId { get; set; }
    public int ListingId { get; set; }
    public decimal MinQuantity { get; set; }
    public decimal UnitPrice { get; set; }
}

/// <summary>Phase 17 (Batch 103): یک ردیف در درخواست جایگزینی پلکان‌های قیمت.</summary>
public sealed class PriceTierItemInput
{
    public decimal MinQuantity { get; set; }
    public decimal UnitPrice { get; set; }
}

/// <summary>Phase 17 (Batch 103): جایگزینی کامل پلکان‌های قیمت یک پیشنهاد فروش.</summary>
public sealed class ReplacePriceTiersRequest
{
    public IList<PriceTierItemInput> Tiers { get; set; } = new List<PriceTierItemInput>();
}