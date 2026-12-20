namespace BusinessLogic.DTOs.Product;

/// <summary>
/// پارامترهای query فهرست محصولات (<c>GET /api/v1/products</c>). Batch 60 (API-10) / Phase 16 (Batch 97).
/// <para>
/// همهٔ شرط‌ها با AND ترکیب می‌شوند: پارامترهای نوع‌دار (<see cref="Q"/>، <see cref="CategoryId"/>،
/// <see cref="SubcategoryId"/>، <see cref="BrandId"/>، <see cref="InStock"/>، <see cref="MinPrice"/>،
/// <see cref="MaxPrice"/>، <see cref="HasDiscount"/>، <see cref="Attrs"/>) و فیلتر زبان کوچک
/// (<see cref="Filter"/>) و قاعدهٔ «فقط محصولات فعال».
/// </para>
/// </summary>
public sealed class ProductListQueryDto
{
    /// <summary>جستجوی متنی در نام یا توضیح محصول با نرمال‌سازی فارسی (حداکثر ۱۰۰ نویسه).</summary>
    public string? Q { get; set; }

    /// <summary>فقط محصولات این دسته و تمام دسته‌های زیرشاخهٔ آن در درخت.</summary>
    public int? CategoryId { get; set; }

    /// <summary>فقط محصولات این زیردسته.</summary>
    public int? SubcategoryId { get; set; }

    /// <summary>فقط محصولات این برند.</summary>
    public int? BrandId { get; set; }

    /// <summary><c>true</c>: فقط کالاهای موجود قابل خرید؛ <c>false</c>: فقط ناموجود.</summary>
    public bool? InStock { get; set; }

    /// <summary>Phase 16 (Batch 97): کمینهٔ قیمت (ریال).</summary>
    public decimal? MinPrice { get; set; }

    /// <summary>Phase 16 (Batch 97): بیشینهٔ قیمت (ریال).</summary>
    public decimal? MaxPrice { get; set; }

    /// <summary>Phase 16 (Batch 97): <c>true</c>: فقط کالاهای دارای تخفیف فعال (CompareAtPrice &gt; Price).</summary>
    public bool? HasDiscount { get; set; }

    /// <summary>
    /// Phase 16 (Batch 97): فیلتر ویژگی‌های فنی به قالب <c>code:v1,v2;code2:true;wattage:500..1500</c>.
    /// بین ویژگی‌ها AND و بین مقدارهای یک ویژگی OR برقرار است.
    /// </summary>
    public string? Attrs { get; set; }

    /// <summary>Phase 17 (Batch 101): فیلتر بر اساس اسلاگ برچسب محصول (مثلاً <c>made-in-iran</c>).</summary>
    public string? Tag { get; set; }

    /// <summary>فیلتر زبان کوچک؛ دستور زبان در <c>docs/api-query-syntax.md</c>.</summary>
    public string? Filter { get; set; }

    /// <summary>
    /// یکی از <c>newest</c>، <c>rating</c>، <c>name</c>، <c>price_asc</c>، <c>price_desc</c>، <c>discount</c>؛
    /// یا فهرست فیلدهای مجاز با ویرگول و <c>-</c> برای نزولی.
    /// </summary>
    public string? Sort { get; set; }

    public int PageNumber { get; set; } = 1;

    public int PageSize { get; set; } = 20;

    /// <summary>فقط برای دارندهٔ مجوز مدیریت کاتالوگ اثر دارد؛ برای بقیه بی‌صدا نادیده گرفته می‌شود.</summary>
    public bool IncludeInactive { get; set; }
}

/// <summary>مرتب‌سازی‌های آمادهٔ فهرست محصولات.</summary>
public enum ProductListSort
{
    /// <summary>جدیدترین اول (زمان ایجاد نزولی).</summary>
    Newest,

    /// <summary>بیشترین امتیاز اول (میانگین امتیاز، سپس تعداد نظر).</summary>
    Rating,

    /// <summary>نام صعودی.</summary>
    Name,

    /// <summary>Phase 16 (Batch 97): ارزان‌ترین اول.</summary>
    PriceAsc,

    /// <summary>Phase 16 (Batch 97): گران‌ترین اول.</summary>
    PriceDesc,

    /// <summary>Phase 16 (Batch 97): بیشترین درصد تخفیف اول.</summary>
    Discount
}

/// <summary>شرط‌های نوع‌دار فهرست محصولات که سرویس روی query اعمال می‌کند.</summary>
public sealed record ProductListCriteria
{
    public static readonly ProductListCriteria None = new();

    public string? Q { get; init; }
    public int? CategoryId { get; init; }
    public int? SubcategoryId { get; init; }
    public int? BrandId { get; init; }
    public bool? InStock { get; init; }
    public decimal? MinPrice { get; init; }
    public decimal? MaxPrice { get; init; }
    public bool? HasDiscount { get; init; }
    public string? Attrs { get; init; }
    public string? Tag { get; init; }

    /// <summary>اگر مقدار داشته باشد جای مرتب‌سازی زبان کوچک را می‌گیرد.</summary>
    public ProductListSort? Sort { get; init; }

    /// <summary>مقدار آمادهٔ <c>sort</c> را می‌شناسد (بدون حساسیت به حروف)؛ برای هر مقدار دیگر <c>null</c>.</summary>
    public static ProductListSort? ParseSortPreset(string? sort)
    {
        return sort?.Trim().ToLowerInvariant() switch
        {
            "newest" => ProductListSort.Newest,
            "rating" => ProductListSort.Rating,
            "name" => ProductListSort.Name,
            "price_asc" => ProductListSort.PriceAsc,
            "price_desc" => ProductListSort.PriceDesc,
            "discount" => ProductListSort.Discount,
            _ => null
        };
    }
}