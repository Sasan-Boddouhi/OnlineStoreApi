using BusinessLogic.DTOs.Search;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 17 (Batch 102) — جست‌وجوی پیشنهادی لحظه‌ای (Autocomplete) با نرمال‌سازی فارسی.</summary>
public interface ISearchSuggestService
{
    Task<SearchSuggestionsDto> SuggestAsync(string? query, int limit = 6, CancellationToken cancellationToken = default);
}