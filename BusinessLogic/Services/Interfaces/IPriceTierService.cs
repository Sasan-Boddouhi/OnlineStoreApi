using BusinessLogic.DTOs.Listing;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 17 (Batch 103): مدیریت پلکان‌های قیمت عمده‌فروشی برای پیشنهادهای فروش.</summary>
public interface IPriceTierService
{
    Task<IReadOnlyList<PriceTierDto>> GetByListingIdAsync(int listingId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PriceTierDto>> ReplaceForListingAsync(int listingId, ReplacePriceTiersRequest request, CancellationToken cancellationToken = default);
}