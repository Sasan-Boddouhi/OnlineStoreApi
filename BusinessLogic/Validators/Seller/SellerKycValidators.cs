using Application.Common.Helpers;
using Application.Entities;
using BusinessLogic.DTOs.Seller;
using BusinessLogic.Validators.Common;
using FluentValidation;
using System.Numerics;

namespace BusinessLogic.Validators.Seller;

/// <summary>
/// Batch 50 (CEO-03): اعتبارسنجی مدارک KYC و شبای فروشنده.
/// قاعده‌ها همان قواعد بانکی ایران هستند: کد ملی ۱۰ رقمی با رقم کنترل، شناسهٔ ملی شرکت ۱۱ رقمی،
/// و شبا با «IR» و ۲۴ رقم که رقم کنترل mod-97 آن درست باشد.
/// </summary>
public class SubmitSellerKycDtoValidator : AbstractValidator<SubmitSellerKycDto>
{
    public SubmitSellerKycDtoValidator()
    {
        RuleFor(x => x.LegalType)
            .IsInEnum().WithMessage("نوع شخصیت حقوقی معتبر نیست.");

        RuleFor(x => x.NationalId)
            .Must(IranianNationalId.IsValid)
            .When(x => x.LegalType == SellerLegalType.Person || !string.IsNullOrWhiteSpace(x.NationalId))
            .WithMessage("کد ملی معتبر نیست.");

        RuleFor(x => x.NationalId)
            .NotEmpty()
            .When(x => x.LegalType == SellerLegalType.Person)
            .WithMessage("برای شخص حقیقی کد ملی الزامی است.");

        RuleFor(x => x.CompanyId)
            .Must(IsCompanyId)
            .When(x => x.LegalType == SellerLegalType.Company || !string.IsNullOrWhiteSpace(x.CompanyId))
            .WithMessage("شناسهٔ ملی شرکت باید ۱۱ رقم باشد.");

        RuleFor(x => x.CompanyId)
            .NotEmpty()
            .When(x => x.LegalType == SellerLegalType.Company)
            .WithMessage("برای شخص حقوقی شناسهٔ ملی شرکت الزامی است.");

        RuleFor(x => x.EconomicCode)
            .Must(IsEconomicCode)
            .When(x => !string.IsNullOrWhiteSpace(x.EconomicCode))
            .WithMessage("کد اقتصادی باید ۱۰ تا ۱۲ رقم باشد.");

        RuleFor(x => x.BusinessPhone)
            .NotEmpty().WithMessage("تلفن کاری الزامی است.")
            .MustBeIranianMobile();

        RuleFor(x => x.Sheba)
            .NotEmpty().WithMessage("شماره شبا الزامی است.")
            .Must(IranianSheba.IsValid).WithMessage("شماره شبا معتبر نیست (IR و ۲۴ رقم با رقم کنترل درست).");

        RuleFor(x => x.BankAccountHolderName)
            .NotEmpty().WithMessage("نام صاحب حساب الزامی است.")
            .MaximumLength(150).WithMessage("نام صاحب حساب نباید بیش از ۱۵۰ کاراکتر باشد.");
    }

    internal static bool IsCompanyId(string? value)
        => !string.IsNullOrWhiteSpace(value) && value.Trim().Length == 11 && value.Trim().All(char.IsAsciiDigit);

    internal static bool IsEconomicCode(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return true;

        var trimmed = value.Trim();
        return trimmed.Length is >= 10 and <= 12 && trimmed.All(char.IsAsciiDigit);
    }
}

/// <summary>Batch 50: دلیل رد/تعلیق در سرویس بررسی می‌شود؛ اینجا فقط طول.</summary>
public class SellerKycDecisionDtoValidator : AbstractValidator<SellerKycDecisionDto>
{
    public SellerKycDecisionDtoValidator()
    {
        RuleFor(x => x.Reason)
            .MaximumLength(500).WithMessage("دلیل نباید بیش از ۵۰۰ کاراکتر باشد.");
    }
}

/// <summary>Batch 50: کد ملی ۱۰ رقمی ایران با رقم کنترل.</summary>
public static class IranianNationalId
{
    public static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        var digits = NormalizeDigits(value);
        if (digits.Length != 10 || !digits.All(char.IsAsciiDigit))
            return false;

        // کدهای تکراری (مثلاً 1111111111) معتبر نیستند.
        if (digits.Distinct().Count() == 1)
            return false;

        var sum = 0;
        for (var i = 0; i < 9; i++)
            sum += (digits[i] - '0') * (10 - i);

        var remainder = sum % 11;
        var check = digits[9] - '0';
        return remainder < 2 ? check == remainder : check == 11 - remainder;
    }

    private static string NormalizeDigits(string value)
    {
        Span<char> buffer = stackalloc char[value.Length];
        var length = 0;
        foreach (var ch in value.Trim())
        {
            if (char.IsWhiteSpace(ch) || ch == '-' || ch == '_')
                continue;

            buffer[length++] = ch switch
            {
                >= '۰' and <= '۹' => (char)('0' + (ch - '۰')),
                >= '٠' and <= '٩' => (char)('0' + (ch - '٠')),
                _ => ch
            };
        }

        return new string(buffer[..length]);
    }
}

/// <summary>Batch 50: شبای ایران (IBAN) — «IR» + ۲۴ رقم، رقم کنترل mod-97.</summary>
public static class IranianSheba
{
    public const int CanonicalLength = 26;

    /// <summary>ورودی را به شکل استاندارد <c>IR</c> + ۲۴ رقم می‌برد (حروف کوچک، فاصله و خط تیره پذیرفته می‌شود).</summary>
    public static bool TryNormalize(string? input, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
            return false;

        var chars = input.Trim().Where(c => !char.IsWhiteSpace(c) && c != '-' && c != '_').ToArray();
        if (chars.Length != CanonicalLength)
            return false;

        var text = new string(chars).ToUpperInvariant();
        if (!text.StartsWith("IR", StringComparison.Ordinal) || !text[2..].All(char.IsAsciiDigit))
            return false;

        canonical = text;
        return true;
    }

    public static bool IsValid(string? value)
    {
        if (!TryNormalize(value, out var sheba))
            return false;

        // استاندارد IBAN: چهار کاراکتر نخست به پایان می‌رود و I=18، R=27 جایگزین می‌شود.
        var rearranged = sheba[4..] + "1827" + sheba[2..4];
        return BigInteger.Parse(rearranged) % 97 == 1;
    }
}