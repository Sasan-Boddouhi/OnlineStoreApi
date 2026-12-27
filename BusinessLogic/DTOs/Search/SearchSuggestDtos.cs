namespace BusinessLogic.DTOs.Search;

/// <summary>Phase 17 (Batch 102) — پاسخ جست‌وجوی پیشنهادی لحظه‌ای (Autocomplete) شامل دسته‌بندی‌ها، برندها و محصولات.</summary>
public sealed class SearchSuggestionsDto
{
    public string Query { get; set; } = string.Empty;
    public List<SearchCategorySuggestionDto> Categories { get; set; } = new();
    public List<SearchBrandSuggestionDto> Brands { get; set; } = new();
    public List<SearchProductSuggestionDto> Products { get; set; } = new();
}

public sealed class SearchCategorySuggestionDto
{
    public int CategoryId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
}

public sealed class SearchBrandSuggestionDto
{
    public int BrandId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
}

public sealed class SearchProductSuggestionDto
{
    public int ProductId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Slug { get; set; } = string.Empty;
    public string? PrimaryImageUrl { get; set; }
    public decimal? MinPrice { get; set; }
    public bool InStock { get; set; }
}