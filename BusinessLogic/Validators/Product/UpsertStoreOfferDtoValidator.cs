using BusinessLogic.DTOs.Product;
using FluentValidation;

namespace BusinessLogic.Validators.Product;

public sealed class UpsertStoreOfferDtoValidator : AbstractValidator<UpsertStoreOfferDto>
{
    public UpsertStoreOfferDtoValidator()
    {
        RuleFor(x => x.Price)
            .GreaterThan(0m).WithMessage("قیمت باید بزرگ‌تر از صفر باشد.");

        RuleFor(x => x.CompareAtPrice)
            .GreaterThan(x => x.Price).When(x => x.CompareAtPrice.HasValue)
            .WithMessage("قیمت خط‌خورده (CompareAtPrice) باید بزرگ‌تر از قیمت فروش باشد.");

        RuleFor(x => x.SaleEndsAtUtc)
            .GreaterThan(x => x.SaleStartsAtUtc!.Value)
            .When(x => x.SaleStartsAtUtc.HasValue && x.SaleEndsAtUtc.HasValue)
            .WithMessage("زمان پایان تخفیف باید بعد از زمان شروع آن باشد.");

        RuleFor(x => x.Status)
            .IsInEnum().WithMessage("وضعیت پیشنهاد فروش معتبر نیست.");

        RuleFor(x => x.AddedQuantity)
            .GreaterThan(0m).When(x => x.AddedQuantity.HasValue)
            .WithMessage("مقدار موجودی افزوده‌شده باید بزرگ‌تر از صفر باشد.");

        RuleFor(x => x.WarehouseId)
            .GreaterThan(0).When(x => x.WarehouseId.HasValue)
            .WithMessage("شناسهٔ انبار معتبر نیست.");
    }
}