using Application.Entities;

namespace BusinessLogic.DTOs.Storefront;

public sealed class StoreBannerDto
{
    public int StoreBannerId { get; set; }
    public BannerPlacement Placement { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Subtitle { get; set; }
    public string ImageUrl { get; set; } = string.Empty;
    public string? MobileImageUrl { get; set; }
    public string? LinkUrl { get; set; }
    public int SortOrder { get; set; }
    public DateTime? StartsAtUtc { get; set; }
    public DateTime? EndsAtUtc { get; set; }
    public bool IsActive { get; set; }
}

public sealed class UpsertStoreBannerDto
{
    public BannerPlacement Placement { get; set; } = BannerPlacement.HeroSlider;
    public string Title { get; set; } = string.Empty;
    public string? Subtitle { get; set; }
    public string ImageUrl { get; set; } = string.Empty;
    public string? MobileImageUrl { get; set; }
    public string? LinkUrl { get; set; }
    public int SortOrder { get; set; }
    public DateTime? StartsAtUtc { get; set; }
    public DateTime? EndsAtUtc { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class StaticPageDto
{
    public int StaticPageId { get; set; }
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ContentHtml { get; set; } = string.Empty;
    public string? MetaTitle { get; set; }
    public string? MetaDescription { get; set; }
    public bool IsPublished { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class UpsertStaticPageDto
{
    public string Slug { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ContentHtml { get; set; } = string.Empty;
    public string? MetaTitle { get; set; }
    public string? MetaDescription { get; set; }
    public bool IsPublished { get; set; } = true;
}

public sealed class NavigationMenuItemDto
{
    public int NavigationMenuItemId { get; set; }
    public MenuLocation MenuLocation { get; set; }
    public int? ParentId { get; set; }
    public string Label { get; set; } = string.Empty;
    public string? Url { get; set; }
    public int? CategoryId { get; set; }
    public string? CategorySlug { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; }
    public List<NavigationMenuItemDto> Children { get; set; } = new();
}

public sealed class UpsertNavigationMenuItemDto
{
    public MenuLocation MenuLocation { get; set; } = MenuLocation.Header;
    public int? ParentId { get; set; }
    public string Label { get; set; } = string.Empty;
    public string? Url { get; set; }
    public int? CategoryId { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
}