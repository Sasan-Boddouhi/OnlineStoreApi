using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace DataLayer.Context;

/// <summary>
/// Batch 55 (API-01): EF مقادیر تاریخ ذخیره‌شده را با <see cref="DateTimeKind.Unspecified"/> برمی‌گرداند.
/// این تبدیل مدل‌سطح، هنگام خواندن و نوشتن، Kind را Utc می‌کند؛ نوع ستون تغییر نمی‌کند (بدون تغییر اسکیما).
/// </summary>
public sealed class UtcDateTimeValueConverter : ValueConverter<DateTime, DateTime>
{
    public UtcDateTimeValueConverter()
        : base(
            value => value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc),
            value => value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc))
    {
    }
}

/// <summary>نسخهٔ تهی‌پذیر همان تبدیل؛ null دست‌نخورده می‌ماند.</summary>
public sealed class NullableUtcDateTimeValueConverter : ValueConverter<DateTime?, DateTime?>
{
    public NullableUtcDateTimeValueConverter()
        : base(
            value => value.HasValue
                ? (value.Value.Kind == DateTimeKind.Utc
                    ? value
                    : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc))
                : value,
            value => value.HasValue
                ? (value.Value.Kind == DateTimeKind.Utc
                    ? value
                    : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc))
                : value)
    {
    }
}
