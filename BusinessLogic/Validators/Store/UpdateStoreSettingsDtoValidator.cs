using BusinessLogic.DTOs.Store;
using FluentValidation;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BusinessLogic.Validators.Store;

public sealed partial class UpdateStoreSettingsDtoValidator : AbstractValidator<UpdateStoreSettingsDto>
{
    public UpdateStoreSettingsDtoValidator()
    {
        RuleFor(x => x.StoreMode)
            .IsInEnum().WithMessage("حالت فروشگاه معتبر نیست.");

        RuleFor(x => x.StoreName)
            .NotEmpty().WithMessage("نام فروشگاه الزامی است.")
            .MaximumLength(150).WithMessage("نام فروشگاه نباید بیش از ۱۵۰ کاراکتر باشد.");

        RuleFor(x => x.Tagline)
            .MaximumLength(300).WithMessage("شعار فروشگاه نباید بیش از ۳۰۰ کاراکتر باشد.");

        RuleFor(x => x.LogoUrl)
            .MaximumLength(500)
            .Must(BeValidUrlOrRelative).When(x => !string.IsNullOrWhiteSpace(x.LogoUrl))
            .WithMessage("آدرس لوگو معتبر نیست.");

        RuleFor(x => x.FaviconUrl)
            .MaximumLength(500)
            .Must(BeValidUrlOrRelative).When(x => !string.IsNullOrWhiteSpace(x.FaviconUrl))
            .WithMessage("آدرس آیکون سایت معتبر نیست.");

        RuleFor(x => x.PrimaryColor)
            .Must(c => HexColorRegex().IsMatch(c!)).When(x => !string.IsNullOrWhiteSpace(x.PrimaryColor))
            .WithMessage("رنگ اصلی باید کد هگز ۶ رقمی مانند #2563EB باشد.");

        RuleFor(x => x.SecondaryColor)
            .Must(c => HexColorRegex().IsMatch(c!)).When(x => !string.IsNullOrWhiteSpace(x.SecondaryColor))
            .WithMessage("رنگ ثانویه باید کد هگز ۶ رقمی مانند #1E293B باشد.");

        RuleFor(x => x.SupportPhone)
            .MaximumLength(30);

        RuleFor(x => x.SupportEmail)
            .MaximumLength(200)
            .EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.SupportEmail))
            .WithMessage("ایمیل پشتیبانی معتبر نیست.");

        RuleFor(x => x.Address)
            .MaximumLength(500);

        RuleFor(x => x.EnamadHtml)
            .MaximumLength(2000);

        RuleFor(x => x.SocialLinksJson)
            .MaximumLength(2000)
            .Must(BeValidJsonObject).When(x => !string.IsNullOrWhiteSpace(x.SocialLinksJson))
            .WithMessage("ساختار JSON شبکه‌های اجتماعی معتبر نیست.");

        RuleFor(x => x.SeoTitle)
            .MaximumLength(200);

        RuleFor(x => x.SeoDescription)
            .MaximumLength(500);

        RuleFor(x => x.FreeShippingThresholdRial)
            .GreaterThanOrEqualTo(0m).When(x => x.FreeShippingThresholdRial.HasValue)
            .WithMessage("آستانهٔ ارسال رایگان نمی‌تواند منفی باشد.");

        RuleFor(x => x.CurrencyLabel)
            .NotEmpty().WithMessage("برچسب واحد پول الزامی است.")
            .MaximumLength(30).WithMessage("برچسب واحد پول نباید بیش از ۳۰ کاراکتر باشد.");
    }

    private static bool BeValidUrlOrRelative(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return true;

        var trimmed = url.Trim();
        if (trimmed.StartsWith('/') && !trimmed.StartsWith("//", StringComparison.Ordinal))
            return true;

        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    private static bool BeValidJsonObject(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return true;

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColorRegex();
}