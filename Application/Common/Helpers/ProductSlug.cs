using System.Text;

namespace Application.Common.Helpers;

/// <summary>
/// Batch 61 (S9): ساخت شناسهٔ یکتای سئو از نام محصول. حروف فارسی و ارقام حفظ می‌شوند؛
/// هر چیز دیگر (فاصله، خط تیره، نقطه، اسلش) به یک خط تیره تبدیل می‌شود.
/// </summary>
public static class ProductSlug
{
    public const int MaxLength = 100;

    public static string FromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "product";

        var text = name.Trim().ToLowerInvariant();
        var builder = new StringBuilder(text.Length);
        var lastWasDash = false;

        foreach (var character in text)
        {
            if (char.IsLetterOrDigit(character))
            {
                builder.Append(character);
                lastWasDash = false;
            }
            else if (!lastWasDash && builder.Length > 0)
            {
                builder.Append('-');
                lastWasDash = true;
            }
        }

        var slug = builder.ToString().Trim('-');
        if (slug.Length > MaxLength)
            slug = slug[..MaxLength].Trim('-');

        return string.IsNullOrEmpty(slug) ? "product" : slug;
    }
}
