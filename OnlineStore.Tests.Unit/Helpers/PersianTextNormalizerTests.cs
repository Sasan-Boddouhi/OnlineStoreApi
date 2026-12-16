using Application.Common.Helpers;
using FluentAssertions;

namespace OnlineStore.Tests.Unit.Helpers;

/// <summary>Phase 16 (Batch 97) — تست نرمال‌سازی متن فارسی (حروف عربی، ارقام و نیم‌فاصله).</summary>
public class PersianTextNormalizerTests
{
    [Theory]
    [InlineData("دريل شارژي ۱۲ ولت كيت", "دریل شارژی 12 ولت کیت")]
    [InlineData("تي‌شرت   نخي  ٠٩١٢", "تی شرت نخی 0912")]
    [InlineData("أدوات كهربائية", "ادوات کهرباییه")]
    public void Normalize_ConvertsArabicCharsDigitsAndWhitespace(string input, string expected)
    {
        PersianTextNormalizer.Normalize(input).Should().Be(expected);
    }
}