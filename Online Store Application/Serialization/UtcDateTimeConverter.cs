using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Online_Store_Application.Serialization;

/// <summary>
/// Batch 55 (API-01): همهٔ زمان‌های پاسخ ISO-8601 با مارکر <c>Z</c> نوشته می‌شوند و در ورودی همیشه UTC هستند.
/// EF ممکن است <see cref="DateTimeKind.Unspecified"/> برگرداند؛ نوشتن آن با <c>Z</c> می‌گویید زمان UTC است.
/// </summary>
public sealed class UtcDateTimeJsonConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException("تاریخ باید رشتهٔ ISO-8601 باشد.");

        var text = reader.GetString();
        if (!DateTime.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var value))
            throw new JsonException("تاریخ با قالب ISO-8601 قابل خواندن نیست.");

        return DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
    {
        var utc = value.Kind == DateTimeKind.Utc ? value : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        writer.WriteStringValue(utc.ToString("O", CultureInfo.InvariantCulture));
    }
}

/// <summary>نسخهٔ تهی‌پذیر همان تبدیل؛ <c>null</c> به‌صورت JSON null نوشته می‌شود.</summary>
public sealed class NullableUtcDateTimeJsonConverter : JsonConverter<DateTime?>
{
    public override DateTime? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;

        if (reader.TokenType != JsonTokenType.String)
            throw new JsonException("تاریخ باید رشتهٔ ISO-8601 باشد.");

        var text = reader.GetString();
        if (!DateTime.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var value))
            throw new JsonException("تاریخ با قالب ISO-8601 قابل خواندن نیست.");

        return DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }

    public override void Write(Utf8JsonWriter writer, DateTime? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        var utc = value.Value.Kind == DateTimeKind.Utc ? value.Value : DateTime.SpecifyKind(value.Value, DateTimeKind.Utc);
        writer.WriteStringValue(utc.ToString("O", CultureInfo.InvariantCulture));
    }
}
