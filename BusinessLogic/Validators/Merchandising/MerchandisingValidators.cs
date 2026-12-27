using BusinessLogic.DTOs.Merchandising;
using FluentValidation;
using System.Text.RegularExpressions;

namespace BusinessLogic.Validators.Merchandising;

public sealed partial class CreateProductTagDtoValidator : AbstractValidator<CreateProductTagDto>
{
    public CreateProductTagDtoValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.Slug).MaximumLength(100);
        RuleFor(x => x.ColorHex)
            .Must(c => HexColorRegex().IsMatch(c!)).When(x => !string.IsNullOrWhiteSpace(x.ColorHex))
            .WithMessage("کد رنگ باید هگز ۶ رقمی مانند #EF4444 باشد.");
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColorRegex();
}

public sealed class UpsertProductCollectionDtoValidator : AbstractValidator<UpsertProductCollectionDto>
{
    public UpsertProductCollectionDtoValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Slug).MaximumLength(150);
        RuleFor(x => x.Description).MaximumLength(1000);
        RuleFor(x => x.BannerImageUrl)
            .MaximumLength(500)
            .Must(BeSafeUrl).When(x => !string.IsNullOrWhiteSpace(x.BannerImageUrl))
            .WithMessage("آدرس تصویر بنر معتبر نیست.");
        RuleFor(x => x.EndsAtUtc)
            .GreaterThan(x => x.StartsAtUtc!.Value)
            .When(x => x.StartsAtUtc.HasValue && x.EndsAtUtc.HasValue)
            .WithMessage("زمان پایان کالکشن باید بعد از زمان شروع آن باشد.");
    }

    private static bool BeSafeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return true;
        var trimmed = url.Trim();
        if (trimmed.StartsWith('/') && !trimmed.StartsWith("//", StringComparison.Ordinal))
            return true;
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}

public sealed class SetProductRelationsDtoValidator : AbstractValidator<SetProductRelationsDto>
{
    public SetProductRelationsDtoValidator()
    {
        RuleFor(x => x.Relations).NotNull();
        RuleForEach(x => x.Relations).ChildRules(r =>
        {
            r.RuleFor(i => i.RelatedProductId).GreaterThan(0);
            r.RuleFor(i => i.RelationType).IsInEnum();
        });
    }
}