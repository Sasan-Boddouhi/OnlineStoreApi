using BusinessLogic.DTOs.Listing;
using BusinessLogic.DTOs.Product;
using BusinessLogic.DTOs.Seller;

namespace BusinessLogic.Services.Interfaces
{
    public interface ISellerService
    {
        Task<SellerDto> CreateAsync(CreateSellerDto dto, CancellationToken cancellationToken = default);
        Task<SellerDto> GetByIdAsync(int sellerId, CancellationToken cancellationToken = default);

        /// <summary>Batch 50: نمای عمومی فروشندهٔ تأییدشده و فعال (بدون دادهٔ خصوصی)؛ بقیه 404.</summary>
        Task<SellerPublicDto> GetPublicByIdAsync(int sellerId, CancellationToken cancellationToken = default);

        /// <summary>Phase 17 (Batch 116): نمای عمومی فروشندهٔ تأییدشده و فعال بر اساس Slug (بدون دادهٔ خصوصی)؛ بقیه 404.</summary>
        Task<SellerPublicDto> GetPublicBySlugAsync(string slug, CancellationToken cancellationToken = default);

        /// <summary>
        /// Phase 8 (R36): پروفایل فروشگاهِ کاربر جاری.
        /// اگر کاربر فروشگاه نداشته باشد null برمی‌گردد (کنترلر 404 می‌دهد).
        /// </summary>
        Task<SellerDto?> GetByUserIdAsync(int userId, CancellationToken cancellationToken = default);
        Task<BusinessLogic.DTOs.Shared.PagedResult<SellerDto>> GetAllAsync(int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default);
        Task<SellerDto> UpdateProfileAsync(int sellerId, UpdateSellerProfileDto dto, CancellationToken cancellationToken = default);
        Task<SellerDto> UpdateAsync(int sellerId, UpdateSellerDto dto, CancellationToken cancellationToken = default);
        Task DeleteAsync(int sellerId, CancellationToken cancellationToken = default);

        // Batch 50 (CEO-03): احراز هویت فروشنده و حساب بانکی.
        Task<SellerDto> SubmitKycAsync(int userId, SubmitSellerKycDto dto, CancellationToken cancellationToken = default);
        Task<SellerDto> ApproveKycAsync(int sellerId, SellerKycDecisionDto dto, CancellationToken cancellationToken = default);
        Task<SellerDto> RejectKycAsync(int sellerId, SellerKycDecisionDto dto, CancellationToken cancellationToken = default);
        Task<SellerDto> SuspendKycAsync(int sellerId, SellerKycDecisionDto dto, CancellationToken cancellationToken = default);

        Task<SellerProductDto> CreateListingAsync(CreateSellerProductDto dto, CancellationToken cancellationToken = default);
        Task<SellerProductDto> GetListingAsync(int listingId, CancellationToken cancellationToken = default);
        Task<BusinessLogic.DTOs.Shared.PagedResult<SellerProductDto>> GetListingsAsync(int? sellerId = null, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default);
        Task<IReadOnlyList<VariantListingDto>> GetListingsByVariantIdAsync(int variantId, CancellationToken cancellationToken = default);
        Task<SellerProductDto> UpdateListingAsync(int sellerId, int listingId, UpdateSellerProductDto dto, CancellationToken cancellationToken = default);

        // M7.1: Listing CRUD completion
        Task<bool> DeleteListingAsync(int sellerId, int listingId, CancellationToken cancellationToken = default);
        Task<SellerProductDto?> UpdateListingPriceAsync(int sellerId, int listingId, decimal newPrice, CancellationToken cancellationToken = default);
    }
}