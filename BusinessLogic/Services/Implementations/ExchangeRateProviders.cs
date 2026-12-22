using Application.Options;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Globalization;
using System.Text.Json;

namespace BusinessLogic.Services.Implementations;

/// <summary>ارائه‌دهندهٔ دستی نرخ ارز (پیش‌فرض ایمن وقتی هنوز کلید API تنظیم نشده است).</summary>
public sealed class ManualExchangeRateProvider : IExchangeRateProvider
{
    public string ProviderName => "Manual";

    public Task<IReadOnlyDictionary<string, decimal>> FetchMarketRatesRialAsync(
        IReadOnlyCollection<string> currencyCodes,
        CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyDictionary<string, decimal>>(new Dictionary<string, decimal>());
}

/// <summary>
/// ارائه‌دهندهٔ تجاری نوسان (navasan.tech) برای نرخ‌های بازار آزاد ایران (دلار، لیر، یورو).
/// اعداد نوسان به تومان هستند و خودکار با ضرب در ۱۰ به ریال کامل تبدیل می‌شوند.
/// </summary>
public sealed class NavasanExchangeRateProvider : IExchangeRateProvider
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ExchangeRateOptions _options;
    private readonly ILogger<NavasanExchangeRateProvider> _logger;

    public string ProviderName => "Navasan";

    public NavasanExchangeRateProvider(
        IHttpClientFactory httpClientFactory,
        IOptions<ExchangeRateOptions> options,
        ILogger<NavasanExchangeRateProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<IReadOnlyDictionary<string, decimal>> FetchMarketRatesRialAsync(
        IReadOnlyCollection<string> currencyCodes,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(_options.NavasanApiKey))
        {
            _logger.LogWarning("Navasan API key is missing; skipping exchange rate fetch.");
            return result;
        }

        var baseUrl = _options.NavasanBaseUrl.TrimEnd('/');
        var separator = baseUrl.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        var requestUrl = $"{baseUrl}{separator}api_key={Uri.EscapeDataString(_options.NavasanApiKey.Trim())}";

        using var client = _httpClientFactory.CreateClient("ExchangeRate");
        client.Timeout = TimeSpan.FromSeconds(Math.Clamp(_options.HttpTimeoutSeconds, 2, 30));

        using var response = await client.GetAsync(requestUrl, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        foreach (var currency in currencyCodes)
        {
            if (!_options.NavasanSymbolMap.TryGetValue(currency, out var symbol) || string.IsNullOrWhiteSpace(symbol))
                continue;

            var value = JsonRateExtractor.TryReadDecimal(doc.RootElement, $"{symbol}.value");
            if (value is > 0m)
                result[currency.ToUpperInvariant()] = decimal.Ceiling(value.Value * 10m); // تومان → ریال کامل
        }

        return result;
    }
}

/// <summary>
/// ارائه‌دهندهٔ عمومی HTTP JSON برای اتصال آسان به wrapper اختصاصی TGJU، AlanChand، BrsApi یا سرویس داخلی
/// تنها از طریق تنظیمات appsettings / متغیر محیطی بدون تغییر کد.
/// </summary>
public sealed class CustomJsonExchangeRateProvider : IExchangeRateProvider
{
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ExchangeRateOptions _options;
    private readonly ILogger<CustomJsonExchangeRateProvider> _logger;

    public string ProviderName => "CustomJson";

    public CustomJsonExchangeRateProvider(
        IHttpClientFactory httpClientFactory,
        IOptions<ExchangeRateOptions> options,
        ILogger<CustomJsonExchangeRateProvider> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<IReadOnlyDictionary<string, decimal>> FetchMarketRatesRialAsync(
        IReadOnlyCollection<string> currencyCodes,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(_options.CustomJsonUrl)
            || !Uri.TryCreate(_options.CustomJsonUrl, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            _logger.LogWarning("CustomJson exchange rate URL is not configured or invalid.");
            return result;
        }

        using var client = _httpClientFactory.CreateClient("ExchangeRate");
        client.Timeout = TimeSpan.FromSeconds(Math.Clamp(_options.HttpTimeoutSeconds, 2, 30));

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (!string.IsNullOrWhiteSpace(_options.CustomAuthHeaderName)
            && !string.IsNullOrWhiteSpace(_options.CustomAuthHeaderValue))
        {
            request.Headers.TryAddWithoutValidation(_options.CustomAuthHeaderName.Trim(), _options.CustomAuthHeaderValue.Trim());
        }

        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        var multiplier = string.Equals(_options.CustomJsonUnit, "Rial", StringComparison.OrdinalIgnoreCase) ? 1m : 10m;

        foreach (var currency in currencyCodes)
        {
            if (!_options.CustomJsonPaths.TryGetValue(currency, out var path) || string.IsNullOrWhiteSpace(path))
                continue;

            var value = JsonRateExtractor.TryReadDecimal(doc.RootElement, path);
            if (value is > 0m)
                result[currency.ToUpperInvariant()] = decimal.Ceiling(value.Value * multiplier);
        }

        return result;
    }
}

public static class JsonRateExtractor
{
    public static decimal? TryReadDecimal(JsonElement root, string dotPath)
    {
        var current = root;
        foreach (var segment in dotPath.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(segment, out var next))
                return null;
            current = next;
        }

        if (current.ValueKind == JsonValueKind.Number && current.TryGetDecimal(out var numeric))
            return numeric;

        if (current.ValueKind == JsonValueKind.String)
        {
            var cleaned = current.GetString()?.Replace(",", string.Empty).Replace(" ", string.Empty).Trim();
            if (decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
        }

        return null;
    }
}