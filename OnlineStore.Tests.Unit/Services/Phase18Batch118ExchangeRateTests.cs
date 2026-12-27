using Application.Entities;
using Application.Exceptions;
using BusinessLogic.Services.Implementations;
using FluentAssertions;
using System.Text.Json;

namespace OnlineStore.Tests.Unit.Services;

public sealed class Phase18Batch118ExchangeRateTests
{
    [Fact]
    public void ExchangeRate_ComputeEffectiveRate_AppliesSpreadAndRoundsUp()
    {
        var now = new DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);
        var rate = new ExchangeRate
        {
            CurrencyCode = "TRY",
            MarketRateRial = 64_000m,
            SpreadPercent = 2.0m,
            RoundingStepRial = 1_000m
        };

        // 64,000 * 1.02 = 65,280 -> rounded up to nearest 1,000 = 66,000 Rial (6,600 Toman)
        rate.ComputeEffectiveRate(now).Should().Be(66_000m);
    }

    [Fact]
    public void ExchangeRate_ManualOverride_TakesPrecedenceUntilExpiry()
    {
        var now = new DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);
        var rate = new ExchangeRate
        {
            CurrencyCode = "TRY",
            MarketRateRial = 64_000m,
            SpreadPercent = 2.0m,
            RoundingStepRial = 1_000m,
            ManualOverrideRateRial = 70_000m,
            ManualOverrideExpiresAtUtc = now.AddMinutes(10)
        };

        rate.ComputeEffectiveRate(now).Should().Be(70_000m);
        rate.ComputeEffectiveRate(now.AddMinutes(15)).Should().Be(66_000m);
    }

    [Fact]
    public void JsonRateExtractor_ReadsNumericAndCommaFormattedStrings()
    {
        using var doc = JsonDocument.Parse("""{"try":{"value":"6,450.5"},"usd":{"value":82500}}""");
        JsonRateExtractor.TryReadDecimal(doc.RootElement, "try.value").Should().Be(6450.5m);
        JsonRateExtractor.TryReadDecimal(doc.RootElement, "usd.value").Should().Be(82500m);
        JsonRateExtractor.TryReadDecimal(doc.RootElement, "eur.value").Should().BeNull();
    }

    [Theory]
    [InlineData("https://www.trendyol.com/nike/air-force-1-p-123", "trendyol.com", "Trendyol", "TRY")]
    [InlineData("https://www.zara.com/tr/tr/jacket-p012345.html", "zara.com", "ZARA", "TRY")]
    [InlineData("https://www.hepsiburada.com/product-p-1", "hepsiburada.com", "Hepsiburada", "TRY")]
    [InlineData("https://www.amazon.com/dp/B08N5WRWNW", "amazon.com", "Amazon US", "USD")]
    [InlineData("https://www.amazon.de/dp/B08N5WRWNW", "amazon.de", "Amazon DE", "EUR")]
    public void UrlProductInspector_ClassifyUrl_DetectsStoreAndCurrency(
        string url, string expectedDomain, string expectedStore, string expectedCurrency)
    {
        var (_, domain, store, currency) = UrlProductInspector.ClassifyUrl(url);
        domain.Should().Be(expectedDomain);
        store.Should().Be(expectedStore);
        currency.Should().Be(expectedCurrency);
    }

    [Theory]
    [InlineData("ftp://example.com/item")]
    [InlineData("javascript:alert(1)")]
    [InlineData("not-a-url")]
    public void UrlProductInspector_ClassifyUrl_RejectsInvalidSchemes(string badUrl)
    {
        Action act = () => UrlProductInspector.ClassifyUrl(badUrl);
        act.Should().Throw<UnprocessableEntityException>();
    }
}