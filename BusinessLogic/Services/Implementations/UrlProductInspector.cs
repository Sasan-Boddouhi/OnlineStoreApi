using BusinessLogic.DTOs.ProxyOrder;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Phase 18 (Batch 118) — استخراج ایمن عنوان، تصویر، قیمت و واحد پول از لینک محصول خارجی:
/// - محافظت کامل در برابر SSRF (رد IP خصوصی/محلی/لینک‌لوکال، بررسی DNS و کنترل دستی redirect)
/// - سقف حجم ۱٫۵ مگابایت و تایم‌اوت کوتاه
/// - بدون هیچ‌گونه تلاش برای دورزدن کپچا یا Cloudflare (در صورت بلاک، بازگشت تمیز به ورود دستی + حدس ارز از دامنه)
/// </summary>
public static partial class UrlProductInspector
{
    private const int MaxBytes = 1_500_000;
    private const int MaxRedirects = 3;

    private static readonly Dictionary<string, (string StoreName, string Currency)> KnownStores = new(StringComparer.OrdinalIgnoreCase)
    {
        ["trendyol.com"] = ("Trendyol", "TRY"),
        ["hepsiburada.com"] = ("Hepsiburada", "TRY"),
        ["lcw.com"] = ("LC Waikiki", "TRY"),
        ["lcwaikiki.com"] = ("LC Waikiki", "TRY"),
        ["amazon.com.tr"] = ("Amazon Turkey", "TRY"),
        ["defacto.com.tr"] = ("DeFacto", "TRY"),
        ["koton.com"] = ("Koton", "TRY"),
        ["boyner.com.tr"] = ("Boyner", "TRY"),
        ["flo.com.tr"] = ("FLO", "TRY"),
        ["n11.com"] = ("n11", "TRY"),
        ["adidas.com.tr"] = ("Adidas TR", "TRY"),
        ["nike.com"] = ("Nike", "TRY"),
        ["amazon.com"] = ("Amazon US", "USD"),
        ["amazon.de"] = ("Amazon DE", "EUR")
    };

    public static (string NormalizedUrl, string Domain, string? StoreName, string? GuessedCurrency) ClassifyUrl(string rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)
            || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new Application.Exceptions.UnprocessableEntityException(
                Application.Exceptions.ErrorCodes.ProxyUrlInvalid.Message,
                Application.Exceptions.ErrorCodes.ProxyUrlInvalid.Code);
        }

        var domain = uri.IdnHost.ToLowerInvariant();
        if (domain.StartsWith("www.", StringComparison.Ordinal))
            domain = domain[4..];

        string? storeName = null;
        string? guessedCurrency = null;

        // Zara / Mango / Bershka / Pull&Bear / Stradivarius often use /tr/ path for Turkey!
        var pathLower = uri.AbsolutePath.ToLowerInvariant();
        var isTurkeyPath = pathLower.StartsWith("/tr/", StringComparison.Ordinal) || pathLower.Equals("/tr", StringComparison.Ordinal)
                           || pathLower.StartsWith("/tr-", StringComparison.Ordinal);

        if (domain.EndsWith(".com.tr", StringComparison.Ordinal) || domain.EndsWith(".tr", StringComparison.Ordinal))
            guessedCurrency = "TRY";

        foreach (var (knownDomain, info) in KnownStores)
        {
            if (domain == knownDomain || domain.EndsWith("." + knownDomain, StringComparison.Ordinal))
            {
                storeName = info.StoreName;
                guessedCurrency = info.Currency;
                break;
            }
        }

        if (guessedCurrency is null && isTurkeyPath)
            guessedCurrency = "TRY";

        if (storeName is null && (domain.Contains("zara.com") || domain.Contains("mango.com") || domain.Contains("bershka.com")
                                  || domain.Contains("pullandbear.com") || domain.Contains("stradivarius.com")))
        {
            storeName = domain.Split('.')[0].ToUpperInvariant();
            if (isTurkeyPath)
                guessedCurrency = "TRY";
        }

        return (uri.ToString(), domain, storeName, guessedCurrency);
    }

    public static async Task<InspectProxyUrlResultDto> InspectAsync(
        IHttpClientFactory httpClientFactory,
        string rawUrl,
        int timeoutSeconds,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var (normalizedUrl, domain, storeName, guessedCurrency) = ClassifyUrl(rawUrl);

        try
        {
            var currentUri = new Uri(normalizedUrl);
            using var handler = new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5) };
            using var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(Math.Clamp(timeoutSeconds, 2, 10))
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (compatible; OnlineStorePricePreview/1.0)");
            client.DefaultRequestHeaders.Accept.ParseAdd("text/html,application/xhtml+xml");

            HttpResponseMessage? response = null;
            for (var hop = 0; hop <= MaxRedirects; hop++)
            {
                if (!await IsPublicHostAsync(currentUri, cancellationToken))
                {
                    return BuildFallback(normalizedUrl, domain, storeName, guessedCurrency, "blocked_private_host",
                        "این آدرس قابل بررسی نیست؛ لطفاً قیمت و واحد پول را دستی وارد کنید.");
                }

                response?.Dispose();
                response = await client.GetAsync(currentUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

                if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found
                    or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
                {
                    var location = response.Headers.Location;
                    if (location is null)
                        break;

                    currentUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
                    if (currentUri.Scheme != Uri.UriSchemeHttp && currentUri.Scheme != Uri.UriSchemeHttps)
                        break;
                    continue;
                }

                break;
            }

            if (response is null)
                return BuildFallback(normalizedUrl, domain, storeName, guessedCurrency, "no_response",
                    "پاسخی از سایت مقصد دریافت نشد؛ لطفاً قیمت را دستی وارد کنید.");

            using (response)
            {
                if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                {
                    return BuildFallback(normalizedUrl, domain, storeName, guessedCurrency, "blocked_or_protected",
                        "سایت مقصد اجازهٔ خواندن خودکار قیمت را نمی‌دهد؛ لطفاً قیمت و مشخصات کالا را دستی وارد کنید.");
                }

                if (!response.IsSuccessStatusCode)
                {
                    return BuildFallback(normalizedUrl, domain, storeName, guessedCurrency, $"http_{(int)response.StatusCode}",
                        "امکان دریافت خودکار اطلاعات از این لینک نبود؛ لطفاً قیمت را دستی وارد کنید.");
                }

                var html = await ReadLimitedStringAsync(response.Content, cancellationToken);
                if (LooksLikeBotChallenge(html))
                {
                    return BuildFallback(normalizedUrl, domain, storeName, guessedCurrency, "bot_challenge",
                        "سایت مقصد دارای صفحهٔ محافظتی است؛ لطفاً قیمت کالا را دستی وارد کنید.");
                }

                var (title, imageUrl, price, currency) = ParseHtmlMetadata(html);
                var resolvedCurrency = NormalizeCurrency(currency) ?? guessedCurrency;

                return new InspectProxyUrlResultDto
                {
                    Detected = price is > 0m || !string.IsNullOrWhiteSpace(title),
                    NormalizedUrl = normalizedUrl,
                    Domain = domain,
                    StoreName = storeName,
                    Title = title,
                    ImageUrl = IsSafeImageUrl(imageUrl) ? imageUrl : null,
                    Price = price is > 0m ? price : null,
                    CurrencyCode = resolvedCurrency,
                    FallbackReason = price is > 0m ? null : "price_not_found",
                    MessageFa = price is > 0m
                        ? "اطلاعات و قیمت محصول شناسایی شد؛ پیش از ثبت نهایی حتماً با صفحهٔ اصلی مطابقت دهید."
                        : "قیمت از لینک قابل تشخیص نبود؛ لطفاً قیمت و واحد پول را دستی وارد کنید."
                };
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or SocketException)
        {
            logger.LogInformation("URL inspect fallback for {Domain}: {Reason}", domain, ex.Message);
            return BuildFallback(normalizedUrl, domain, storeName, guessedCurrency, "fetch_failed",
                "بررسی خودکار لینک انجام نشد؛ لطفاً قیمت و مشخصات کالا را دستی وارد کنید.");
        }
    }

    private static InspectProxyUrlResultDto BuildFallback(
        string normalizedUrl, string domain, string? storeName, string? currency, string reason, string messageFa) => new()
        {
            Detected = false,
            NormalizedUrl = normalizedUrl,
            Domain = domain,
            StoreName = storeName,
            CurrencyCode = currency,
            FallbackReason = reason,
            MessageFa = messageFa
        };

    private static async Task<bool> IsPublicHostAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (uri.IsLoopback)
            return false;

        if (IPAddress.TryParse(uri.IdnHost, out var literalIp))
            return IsPublicIp(literalIp);

        var addresses = await Dns.GetHostAddressesAsync(uri.IdnHost, cancellationToken);
        return addresses.Length > 0 && addresses.All(IsPublicIp);
    }

    private static bool IsPublicIp(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip))
            return false;

        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = ip.GetAddressBytes();
            if (b[0] is 0 or 10 or 127) return false;
            if (b[0] == 169 && b[1] == 254) return false; // link-local / cloud metadata
            if (b[0] == 172 && b[1] is >= 16 and <= 31) return false;
            if (b[0] == 192 && b[1] == 168) return false;
            if (b[0] == 100 && b[1] is >= 64 and <= 127) return false; // CGNAT
            if (b[0] >= 224) return false; // multicast / reserved
            return true;
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6Multicast || ip.IsIPv6SiteLocal || ip.IsIPv6Teredo)
                return false;
            var first = ip.GetAddressBytes()[0];
            if ((first & 0xFE) == 0xFC) return false; // fc00::/7 unique local
            return true;
        }

        return false;
    }

    private static async Task<string> ReadLimitedStringAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[8192];
        using var ms = new MemoryStream();
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken)) > 0)
        {
            var remaining = MaxBytes - (int)ms.Length;
            if (remaining <= 0)
                break;
            ms.Write(buffer, 0, Math.Min(read, remaining));
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static bool LooksLikeBotChallenge(string html)
        => html.Contains("cf-browser-verification", StringComparison.OrdinalIgnoreCase)
           || html.Contains("challenge-platform", StringComparison.OrdinalIgnoreCase)
           || html.Contains("g-recaptcha", StringComparison.OrdinalIgnoreCase)
           || html.Contains("h-captcha", StringComparison.OrdinalIgnoreCase);

    private static (string? Title, string? ImageUrl, decimal? Price, string? Currency) ParseHtmlMetadata(string html)
    {
        string? title = ReadMetaContent(html, "og:title");
        string? imageUrl = ReadMetaContent(html, "og:image");
        var price = TryParsePrice(ReadMetaContent(html, "product:price:amount") ?? ReadMetaContent(html, "og:price:amount"));
        var currency = ReadMetaContent(html, "product:price:currency") ?? ReadMetaContent(html, "og:price:currency");

        foreach (Match match in JsonLdRegex().Matches(html))
        {
            var rawJson = match.Groups[1].Value.Trim();
            if (string.IsNullOrWhiteSpace(rawJson))
                continue;

            try
            {
                using var doc = JsonDocument.Parse(rawJson);
                ExtractFromJsonLd(doc.RootElement, ref title, ref imageUrl, ref price, ref currency);
            }
            catch (JsonException)
            {
                // Ignore malformed JSON-LD blocks
            }
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            var titleMatch = TitleTagRegex().Match(html);
            if (titleMatch.Success)
                title = WebUtility.HtmlDecode(titleMatch.Groups[1].Value).Trim();
        }

        if (title is { Length: > 240 })
            title = title[..240].Trim();

        return (string.IsNullOrWhiteSpace(title) ? null : title, imageUrl, price, currency);
    }

    private static void ExtractFromJsonLd(
        JsonElement el, ref string? title, ref string? imageUrl, ref decimal? price, ref string? currency)
    {
        if (el.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in el.EnumerateArray())
                ExtractFromJsonLd(item, ref title, ref imageUrl, ref price, ref currency);
            return;
        }

        if (el.ValueKind != JsonValueKind.Object)
            return;

        if (el.TryGetProperty("@graph", out var graph))
            ExtractFromJsonLd(graph, ref title, ref imageUrl, ref price, ref currency);

        if (el.TryGetProperty("@type", out var typeEl) && typeEl.ValueKind == JsonValueKind.String
            && string.Equals(typeEl.GetString(), "Product", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(title) && el.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                title = WebUtility.HtmlDecode(nameEl.GetString() ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(imageUrl) && el.TryGetProperty("image", out var imgEl))
            {
                imageUrl = imgEl.ValueKind == JsonValueKind.String
                    ? imgEl.GetString()
                    : imgEl.ValueKind == JsonValueKind.Array && imgEl.GetArrayLength() > 0 && imgEl[0].ValueKind == JsonValueKind.String
                        ? imgEl[0].GetString()
                        : null;
            }

            if (el.TryGetProperty("offers", out var offersEl))
                ExtractOffer(offersEl, ref price, ref currency);
        }
    }

    private static void ExtractOffer(JsonElement offersEl, ref decimal? price, ref string? currency)
    {
        if (offersEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var offer in offersEl.EnumerateArray())
            {
                ExtractOffer(offer, ref price, ref currency);
                if (price.HasValue) return;
            }
            return;
        }

        if (offersEl.ValueKind != JsonValueKind.Object)
            return;

        if (!price.HasValue)
        {
            if (offersEl.TryGetProperty("price", out var pEl))
                price = TryParsePrice(pEl.ToString());
            else if (offersEl.TryGetProperty("lowPrice", out var lpEl))
                price = TryParsePrice(lpEl.ToString());
        }

        if (string.IsNullOrWhiteSpace(currency) && offersEl.TryGetProperty("priceCurrency", out var cEl) && cEl.ValueKind == JsonValueKind.String)
            currency = cEl.GetString();
    }

    private static string? ReadMetaContent(string html, string key)
    {
        foreach (Match m in MetaTagRegex().Matches(html))
        {
            var tag = m.Value;
            if (!tag.Contains(key, StringComparison.OrdinalIgnoreCase))
                continue;
            var contentMatch = ContentAttrRegex().Match(tag);
            if (contentMatch.Success)
                return WebUtility.HtmlDecode(contentMatch.Groups[1].Value).Trim();
        }
        return null;
    }

    private static decimal? TryParsePrice(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var cleaned = raw.Replace("TL", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("TRY", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("₺", string.Empty)
            .Replace("$", string.Empty)
            .Replace("€", string.Empty)
            .Trim();

        // Handle Turkish/European format like "1.299,90" vs US "1,299.90"
        var lastComma = cleaned.LastIndexOf(',');
        var lastDot = cleaned.LastIndexOf('.');
        if (lastComma > lastDot)
            cleaned = cleaned.Replace(".", string.Empty).Replace(',', '.');
        else if (lastDot > lastComma)
            cleaned = cleaned.Replace(",", string.Empty);

        return decimal.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) && parsed > 0m
            ? parsed
            : null;
    }

    private static string? NormalizeCurrency(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return raw.Trim().ToUpperInvariant() switch
        {
            "TRY" or "TL" or "₺" => "TRY",
            "USD" or "$" => "USD",
            "EUR" or "€" => "EUR",
            var other when other.Length is >= 3 and <= 5 => other,
            _ => null
        };
    }

    private static bool IsSafeImageUrl(string? url)
        => !string.IsNullOrWhiteSpace(url)
           && Uri.TryCreate(url, UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    [GeneratedRegex(@"<script[^>]*type\s*=\s*[""']application/ld\+json[""'][^>]*>(.*?)</script>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex JsonLdRegex();

    [GeneratedRegex(@"<meta\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex MetaTagRegex();

    [GeneratedRegex(@"content\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex ContentAttrRegex();

    [GeneratedRegex(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex TitleTagRegex();
}