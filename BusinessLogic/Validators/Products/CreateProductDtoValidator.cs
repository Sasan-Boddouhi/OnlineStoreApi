using BusinessLogic.DTOs.Product;
using FluentValidation;

namespace BusinessLogic.Validators.Products;

public class CreateProductDtoValidator : AbstractValidator<CreateProductDto>
{
    public CreateProductDtoValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty().WithMessage("نام محصول الزامی است")
            .MaximumLength(100).WithMessage("نام محصول حداکثر 100 کاراکتر می‌تواند باشد");

        RuleFor(x => x.SubcategoryId)
            .GreaterThan(0).WithMessage("شناسه زیردسته‌بندی نامعتبر است")
            .When(x => x.SubcategoryId.HasValue);

        RuleFor(x => x.CategoryId)
            .GreaterThan(0).WithMessage("شناسه دسته‌بندی نامعتبر است")
            .When(x => x.CategoryId.HasValue);

        RuleFor(x => x)
            .Must(x => (x.SubcategoryId.HasValue && x.SubcategoryId.Value > 0)
                       || (x.CategoryId.HasValue && x.CategoryId.Value > 0))
            .WithMessage("دست‌کم یکی از دسته‌بندی یا زیردسته‌بندی باید انتخاب شود");

        RuleFor(x => x.Description)
            .MaximumLength(250).WithMessage("توضیحات حداکثر 250 کاراکتر می‌تواند باشد")
            .When(x => !string.IsNullOrEmpty(x.Description));

        RuleFor(x => x.Barcode)
            .MaximumLength(20).WithMessage("بارکد حداکثر 20 کاراکتر است")
            .When(x => !string.IsNullOrEmpty(x.Barcode));
    }
}