using Application.Entities;
using BusinessLogic.DTOs.Store;
using BusinessLogic.Validators.Store;
using FluentAssertions;

namespace OnlineStore.Tests.Unit.Validators;

/// <summary>Phase 16 (Batch 94) — تست اعتبارسنجی تنظیمات فروشگاه.</summary>
public class UpdateStoreSettingsDtoValidatorTests
{
    private readonly UpdateStoreSettingsDtoValidator _validator = new();

    private static UpdateStoreSettingsDto ValidDto() => new()
    {
        StoreMode = StoreMode.SingleVendor,
        StoreName = "ابزارآلات ساسان",
        Tagline = "مرجع تخصصی ابزار صنعتی",
        LogoUrl = "/uploads/logo.png",
        FaviconUrl = "https://cdn.example.ir/favicon.ico",
        PrimaryColor = "#2563EB",
        SecondaryColor = "#0F172A",
        SupportPhone = "02188776655",
        SupportEmail = "support@example.ir",
        SocialLinksJson = "{\"instagram\":\"https://instagram.com/example\"}",
        FreeShippingThresholdRial = 5_000_000m,
        CurrencyLabel = "ریال"
    };

    [Fact]
    public void ValidSettings_PassesValidation()
    {
        var result = _validator.Validate(ValidDto());
        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("blue")]
    [InlineData("#FFF")]
    [InlineData("2563EB")]
    [InlineData("#GGGGGG")]
    public void InvalidHexColor_FailsValidation(string badColor)
    {
        var dto = ValidDto();
        dto.PrimaryColor = badColor;
        var result = _validator.Validate(dto);
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(UpdateStoreSettingsDto.PrimaryColor));
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://files.example.ir/logo.png")]
    [InlineData("//evil.example/logo.png")]
    public void UnsafeLogoUrl_FailsValidation(string badUrl)
    {
        var dto = ValidDto();
        dto.LogoUrl = badUrl;
        var result = _validator.Validate(dto);
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(UpdateStoreSettingsDto.LogoUrl));
    }

    [Fact]
    public void InvalidSocialLinksJson_AndNegativeThreshold_FailValidation()
    {
        var dto = ValidDto();
        dto.SocialLinksJson = "[1, 2, 3]";
        dto.FreeShippingThresholdRial = -100m;

        var result = _validator.Validate(dto);
        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(UpdateStoreSettingsDto.SocialLinksJson));
        result.Errors.Should().Contain(e => e.PropertyName == nameof(UpdateStoreSettingsDto.FreeShippingThresholdRial));
    }
}