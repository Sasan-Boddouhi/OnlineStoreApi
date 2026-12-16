using BusinessLogic.DTOs.Catalog;
using FluentValidation;
using System.Text.RegularExpressions;

namespace BusinessLogic.Validators.Catalog;

public sealed partial class CreateAttributeOptionDtoValidator : AbstractValidator<CreateAttributeOptionDto>
{
    public CreateAttributeOptionDtoValidator()
    {
        RuleFor(x => x.Value)
            .NotEmpty().WithMessage("مقدار گزینه الزامی است.")
            .MaximumLength(100);

        RuleFor(x => x.DisplayLabel)
            .NotEmpty().WithMessage("برچسب نمایشی گزینه الزامی است.")
            .MaximumLength(150);

        RuleFor(x => x.ColorHex)
            .Must(c => HexColorRegex().IsMatch(c!)).When(x => !string.IsNullOrWhiteSpace(x.ColorHex))
            .WithMessage("کد رنگ باید هگز ۶ رقمی مانند #111827 باشد.");
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColorRegex();
}

public sealed partial class CreateAttributeDefinitionDtoValidator : AbstractValidator<CreateAttributeDefinitionDto>
{
    public CreateAttributeDefinitionDtoValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty().WithMessage("کد ویژگی الزامی است.")
            .MaximumLength(64)
            .Must(c => CodeRegex().IsMatch(c ?? string.Empty))
            .WithMessage("کد ویژگی باید فقط شامل حروف کوچک انگلیسی، عدد، خط تیره یا زیرخط باشد.");

        RuleFor(x => x.DisplayName)
            .NotEmpty().WithMessage("نام نمایشی ویژگی الزامی است.")
            .MaximumLength(120);

        RuleFor(x => x.DataType).IsInEnum();
        RuleFor(x => x.Unit).MaximumLength(30);

        RuleForEach(x => x.Options).SetValidator(new CreateAttributeOptionDtoValidator());
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{0,63}$")]
    private static partial Regex CodeRegex();
}

public sealed class UpdateAttributeDefinitionDtoValidator : AbstractValidator<UpdateAttributeDefinitionDto>
{
    public UpdateAttributeDefinitionDtoValidator()
    {
        RuleFor(x => x.DisplayName)
            .NotEmpty().WithMessage("نام نمایشی ویژگی الزامی است.")
            .MaximumLength(120);

        RuleFor(x => x.Unit).MaximumLength(30);
    }
}

public sealed class AssignCategoryAttributeDtoValidator : AbstractValidator<AssignCategoryAttributeDto>
{
    public AssignCategoryAttributeDtoValidator()
    {
        RuleFor(x => x.AttributeDefinitionId)
            .GreaterThan(0).WithMessage("شناسهٔ ویژگی معتبر نیست.");
    }
}

public sealed class SetProductSpecsDtoValidator : AbstractValidator<SetProductSpecsDto>
{
    public SetProductSpecsDtoValidator()
    {
        RuleFor(x => x.Specs).NotNull();
        RuleForEach(x => x.Specs).ChildRules(item =>
        {
            item.RuleFor(i => i.AttributeDefinitionId)
                .GreaterThan(0).WithMessage("شناسهٔ ویژگی معتبر نیست.");
            item.RuleFor(i => i.TextValue).MaximumLength(500);
        });
    }
}