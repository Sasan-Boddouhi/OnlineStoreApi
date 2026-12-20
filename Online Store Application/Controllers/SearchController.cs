using Asp.Versioning;
using BusinessLogic.DTOs.Search;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Online_Store_Application.Controllers;

/// <summary>Phase 17 (Batch 102) — جست‌وجوی پیشنهادی لحظه‌ای (Autocomplete) برای نوار جست‌وجوی فروشگاه.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/search")]
public class SearchController : ControllerBase
{
    private readonly ISearchSuggestService _searchSuggest;

    public SearchController(ISearchSuggestService searchSuggest)
    {
        _searchSuggest = searchSuggest;
    }

    /// <summary>پیشنهاد لحظه‌ای دسته‌بندی‌ها، برندها و محصولات منطبق با عبارت جست‌وجو (با نرمال‌سازی فارسی).</summary>
    [HttpGet("suggest")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(SearchSuggestionsDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<SearchSuggestionsDto>> Suggest(
        [FromQuery] string? q,
        [FromQuery] int limit = 6,
        CancellationToken cancellationToken = default)
        => Ok(await _searchSuggest.SuggestAsync(q, limit, cancellationToken));
}