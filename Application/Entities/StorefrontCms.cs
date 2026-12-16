using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>Phase 16 (Batch 98) — جایگاه نمایش بنر در ویترین فروشگاه.</summary>
public enum BannerPlacement
{
    HeroSlider = 0,
    MidPromo = 1,
    CategoryStrip = 2,
    Sidebar = 3
}

/// <summary>Phase 16 (Batch 98) — بنرهای تبلیغاتی و اسلایدر صفحهٔ اول با امکان زمان‌بندی.</summary>
[Table("StoreBanner")]
public class StoreBanner : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int StoreBannerId { get; set; }

    public BannerPlacement Placement { get; set; } = BannerPlacement.HeroSlider;

    [Required]
    [MaxLength(200)]
    public required string Title { get; set; }

    [MaxLength(300)]
    public string? Subtitle { get; set; }

    [Required]
    [MaxLength(500)]
    public required string ImageUrl { get; set; }

    [MaxLength(500)]
    public string? MobileImageUrl { get; set; }

    [MaxLength(500)]
    public string? LinkUrl { get; set; }

    public int SortOrder { get; set; }

    public DateTime? StartsAtUtc { get; set; }

    public DateTime? EndsAtUtc { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>Phase 16 (Batch 98) — صفحات ثابت فروشگاه (درباره ما، قوانین، رویه بازگشت کالا، سوالات متداول).</summary>
[Table("StaticPage")]
public class StaticPage : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int StaticPageId { get; set; }

    [Required]
    [MaxLength(120)]
    public required string Slug { get; set; }

    [Required]
    [MaxLength(200)]
    public required string Title { get; set; }

    [Required]
    public required string ContentHtml { get; set; }

    [MaxLength(200)]
    public string? MetaTitle { get; set; }

    [MaxLength(500)]
    public string? MetaDescription { get; set; }

    public bool IsPublished { get; set; } = true;

    public DateTime UpdatedAtUtc { get; set; }
}

/// <summary>Phase 16 (Batch 98) — محل نمایش منوی ناوبری.</summary>
public enum MenuLocation
{
    Header = 0,
    Footer = 1,
    Mobile = 2
}

/// <summary>Phase 16 (Batch 98) — آیتم منوی هدر/فوتر/موبایل با ساختار درختی و اتصال اختیاری به دسته‌بندی.</summary>
[Table("NavigationMenuItem")]
public class NavigationMenuItem : AuditableEntity
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int NavigationMenuItemId { get; set; }

    public MenuLocation MenuLocation { get; set; } = MenuLocation.Header;

    public int? ParentId { get; set; }

    [ForeignKey(nameof(ParentId))]
    public virtual NavigationMenuItem? Parent { get; set; }

    public virtual ICollection<NavigationMenuItem> Children { get; set; } = new HashSet<NavigationMenuItem>();

    [Required]
    [MaxLength(120)]
    public required string Label { get; set; }

    [MaxLength(500)]
    public string? Url { get; set; }

    public int? CategoryId { get; set; }

    [ForeignKey(nameof(CategoryId))]
    public virtual ProductCategory? Category { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}