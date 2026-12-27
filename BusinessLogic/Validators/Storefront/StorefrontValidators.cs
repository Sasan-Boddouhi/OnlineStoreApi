using BusinessLogic.DTOs.Storefront;
using FluentValidation;

namespace BusinessLogic.Validators.Storefront;

public sealed class UpsertStoreBannerDtoValidator : AbstractValidator<UpsertStoreBannerDto>
{
    public UpsertStoreBannerDtoValidator()
    {
        RuleFor(x => x.Placement).IsInEnum();
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Subtitle).MaximumLength(300);
        RuleFor(x => x.ImageUrl).NotEmpty().MaximumLength(500).Must(BeSafeUrl).WithMessage("آدرس تصویر بنر معتبر نیست.");
        RuleFor(x => x.MobileImageUrl).MaximumLength(500).Must(BeSafeUrl).When(x => !string.IsNullOrWhiteSpace(x.MobileImageUrl));
        RuleFor(x => x.LinkUrl).MaximumLength(500).Must(BeSafeUrl).When(x => !string.IsNullOrWhiteSpace(x.LinkUrl));
        RuleFor(x => x.EndsAtUtc)
            .GreaterThan(x => x.StartsAtUtc!.Value)
            .When(x => x.StartsAtUtc.HasValue && x.EndsAtUtc.HasValue)
            .WithMessage("زمان پایان نمایش بنر باید بعد از زمان شروع آن باشد.");
    }

    private static bool BeSafeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return false;
        var trimmed = url.Trim();
        if (trimmed.StartsWith('/') && !trimmed.StartsWith("//", StringComparison.Ordinal))
            return true;
        return Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }
}

public sealed class UpsertStaticPageDtoValidator : AbstractValidator<UpsertStaticPageDto>
{
    public UpsertStaticPageDtoValidator()
    {
        RuleFor(x => x.Slug).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.ContentHtml).NotEmpty();
        RuleFor(x => x.MetaTitle).MaximumLength(200);
        RuleFor(x => x.MetaDescription).MaximumLength(500);
    }
}

public sealed class UpsertNavigationMenuItemDtoValidator : AbstractValidator<UpsertNavigationMenuItemDto>
{
    public UpsertNavigationMenuItemDtoValidator()
    {
        RuleFor(x => x.MenuLocation).IsInEnum();
        RuleFor(x => x.Label).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Url).MaximumLength(500);
        RuleFor(x => x.ParentId).GreaterThan(0).When(x => x.ParentId.HasValue);
        RuleFor(x => x.CategoryId).GreaterThan(0).When(x => x.CategoryId.HasValue);
    }
}