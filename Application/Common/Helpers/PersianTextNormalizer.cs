using System.Text;

namespace Application.Common.Helpers;

/// <summary>
/// Phase 16 (Batch 97) — نرمال‌سازی متن فارسی برای جست‌وجوی یکپارچه:
/// تبدیل حروف عربی «ي/ك/ة/أ/إ/آ/ؤ/ئ» به معادل فارسی، تبدیل ارقام فارسی و عربی به لاتین،
/// حذف اعراب (حرکات) و یکدست‌سازی فاصله‌ها.
/// </summary>
public static class PersianTextNormalizer
{
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
            return string.Empty;

        var sb = new StringBuilder(input.Length);
        var prevSpace = false;

        foreach (var ch in input.Trim())
        {
            // حذف حرکات عربی (فتحه، کسره، ضمه، تشدید، تنوین و تطویل)
            if ((ch >= '\u064B' && ch <= '\u065F') || ch == '\u0670' || ch == '\u0640')
                continue;

            var mapped = ch switch
            {
                '\u064A' or '\u0649' or '\u0626' => '\u06CC', // ي / ى / ئ -> ی
                '\u0643' => '\u06A9',                         // ك -> ک
                '\u0629' => '\u0647',                         // ة -> ه
                '\u0623' or '\u0625' or '\u0622' => '\u0627', // أ / إ / آ -> ا
                '\u0624' => '\u0648',                         // ؤ -> و
                '\u200C' or '\u200F' or '\u200E' => ' ',      // نیم‌فاصله و کنترل جهت -> فاصله برای جست‌وجوی راحت‌تر
                >= '\u06F0' and <= '\u06F9' => (char)('0' + (ch - '\u06F0')), // ۰-۹ -> 0-9
                >= '\u0660' and <= '\u0669' => (char)('0' + (ch - '\u0660')), // ٠-٩ -> 0-9
                _ => char.ToLowerInvariant(ch)
            };

            if (char.IsWhiteSpace(mapped))
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(mapped);
                prevSpace = false;
            }
        }

        return sb.ToString().Trim();
    }

    public static string? BuildSearchText(params string?[] parts)
    {
        var combined = Normalize(string.Join(' ', parts.Where(p => !string.IsNullOrWhiteSpace(p))));
        if (string.IsNullOrEmpty(combined))
            return null;

        return combined.Length <= 500 ? combined : combined[..500];
    }
}