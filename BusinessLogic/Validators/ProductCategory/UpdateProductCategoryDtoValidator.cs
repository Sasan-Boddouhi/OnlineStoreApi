using BusinessLogic.DTOs.ProductCategory;
using FluentValidation;

namespace BusinessLogic.Validators.ProductCategory;

public class UpdateProductCategoryDtoValidator : AbstractValidator<UpdateProductCategoryDto>
{
    public UpdateProductCategoryDtoValidator()
    {
        RuleFor(x => x.ProductCategoryId)
            .GreaterThan(0).WithMessage("شناسه دسته‌بندی باید بزرگتر از صفر باشد.");

        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("نام دسته‌بندی الزامی است.")
            .MaximumLength(100).WithMessage("نام دسته‌بندی نباید بیش از ۱۰۰ کاراکتر باشد.");

        RuleFor(x => x.ParentCategoryId)
            .GreaterThan(0).When(x => x.ParentCategoryId.HasValue)
            .WithMessage("شناسهٔ دسته‌بندی والد باید بزرگ‌تر از صفر باشد.");

        RuleFor(x => x)
            .Must(x => !(x.ClearParent && x.ParentCategoryId.HasValue))
            .WithMessage("ارسال هم‌زمان ClearParent و ParentCategoryId مجاز نیست.");

        RuleFor(x => x.Slug)
            .MaximumLength(150);

        RuleFor(x => x.Description)
            .MaximumLength(250);

        RuleFor(x => x.ImageUrl)
            .MaximumLength(500);

        RuleFor(x => x.IconUrl)
            .MaximumLength(500);

        RuleFor(x => x.MetaTitle)
            .MaximumLength(200);

        RuleFor(x => x.MetaDescription)
            .MaximumLength(500);
    }
}