using Application.Entities;
using BusinessLogic.DTOs.Storefront;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 16 (Batch 98) — مدیریت CMS سبک ویترین (بنرها، صفحات ثابت و منوهای ناوبری).</summary>
public interface IStorefrontCmsService
{
    Task<IReadOnlyList<StoreBannerDto>> GetPublicBannersAsync(BannerPlacement? placement = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StoreBannerDto>> GetAllBannersAsync(CancellationToken cancellationToken = default);
    Task<StoreBannerDto> CreateBannerAsync(UpsertStoreBannerDto dto, CancellationToken cancellationToken = default);
    Task<StoreBannerDto?> UpdateBannerAsync(int id, UpsertStoreBannerDto dto, CancellationToken cancellationToken = default);
    Task<bool> DeleteBannerAsync(int id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<StaticPageDto>> GetPublishedPagesAsync(CancellationToken cancellationToken = default);
    Task<StaticPageDto?> GetPublishedPageBySlugAsync(string slug, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<StaticPageDto>> GetAllPagesAsync(CancellationToken cancellationToken = default);
    Task<StaticPageDto> CreatePageAsync(UpsertStaticPageDto dto, CancellationToken cancellationToken = default);
    Task<StaticPageDto?> UpdatePageAsync(int id, UpsertStaticPageDto dto, CancellationToken cancellationToken = default);
    Task<bool> DeletePageAsync(int id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NavigationMenuItemDto>> GetPublicMenusAsync(MenuLocation? location = null, CancellationToken cancellationToken = default);
    Task<NavigationMenuItemDto> CreateMenuItemAsync(UpsertNavigationMenuItemDto dto, CancellationToken cancellationToken = default);
    Task<NavigationMenuItemDto?> UpdateMenuItemAsync(int id, UpsertNavigationMenuItemDto dto, CancellationToken cancellationToken = default);
    Task<bool> DeleteMenuItemAsync(int id, CancellationToken cancellationToken = default);
}