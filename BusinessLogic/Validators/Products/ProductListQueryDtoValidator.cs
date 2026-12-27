using Application.Common.Queries;
using BusinessLogic.DTOs.Product;
using BusinessLogic.Specifications.Products;
using FluentValidation;
using ProductEntity = Application.Entities.Product;

namespace BusinessLogic.Validators.Products;

/// <summary>
/// Batch 60 (API-10) / Phase 16 (Batch 97): پارامترهای نوع‌دار فهرست محصولات؛ خطا از مسیر مدل به 422 VALIDATION_ERROR می‌رسد.
/// </summary>
public sealed class ProductListQueryDtoValidator : AbstractValidator<ProductListQueryDto>
{
    public const int MaxSearchLength = 100;

    private static readonly QueryParseContext<ProductEntity> SortContext = new()
    {
        AllowedFields = new HashSet<string>(ProductQueryConfig.AllowedFields),
        CaseInsensitive = true
    };

    public ProductListQueryDtoValidator()
    {
        RuleFor(x => x.Q)
            .MaximumLength(MaxSearchLength).WithMessage($"عبارت جستجو نباید بیش از {MaxSearchLength} نویسه باشد.");

        RuleFor(x => x.CategoryId)
            .GreaterThan(0).When(x => x.CategoryId.HasValue)
            .WithMessage("شناسهٔ دسته‌بندی باید عددی بزرگ‌تر از صفر باشد.");

        RuleFor(x => x.SubcategoryId)
            .GreaterThan(0).When(x => x.SubcategoryId.HasValue)
            .WithMessage("شناسهٔ زیردسته باید عددی بزرگ‌تر از صفر باشد.");

        RuleFor(x => x.BrandId)
            .GreaterThan(0).When(x => x.BrandId.HasValue)
            .WithMessage("شناسهٔ برند باید عددی بزرگ‌تر از صفر باشد.");

        RuleFor(x => x.MinPrice)
            .GreaterThanOrEqualTo(0m).When(x => x.MinPrice.HasValue)
            .WithMessage("کمینهٔ قیمت نمی‌تواند منفی باشد.");

        RuleFor(x => x.MaxPrice)
            .GreaterThanOrEqualTo(0m).When(x => x.MaxPrice.HasValue)
            .WithMessage("بیشینهٔ قیمت نمی‌تواند منفی باشد.");

        RuleFor(x => x)
            .Must(x => !x.MinPrice.HasValue || !x.MaxPrice.HasValue || x.MinPrice.Value <= x.MaxPrice.Value)
            .WithMessage("کمینهٔ قیمت نمی‌تواند از بیشینهٔ قیمت بزرگ‌تر باشد.");

        RuleFor(x => x.Attrs)
            .MaximumLength(500).WithMessage("پارامتر فیلتر ویژگی‌ها نباید بیش از ۵۰۰ نویسه باشد.");

        RuleFor(x => x.Sort)
            .Must(BeKnownSort)
            .WithMessage("مرتب‌سازی پشتیبانی نمی‌شود؛ مقدارهای مجاز: newest، rating، name، price_asc، price_desc، discount یا فیلدهای مجاز با «-» برای نزولی.");
    }

    private static bool BeKnownSort(string? sort)
    {
        if (string.IsNullOrWhiteSpace(sort))
            return true;

        if (ProductListCriteria.ParseSortPreset(sort) is not null)
            return true;

        return SortParser.TryParse(sort, SortContext).Success;
    }
}