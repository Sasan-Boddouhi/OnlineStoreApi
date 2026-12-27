using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Online_Store_Application.Serialization;

/// <summary>
/// Batch 55 (API-03): مبلغ در JSON همیشه عدد صحیح ریال است. هنگام نوشتن، عضو صحیح بدون اعشار (مثلاً
/// <c>1500000</c> نه <c>1500000.00</c>) نوشته می‌شود؛ هنگام خواندن، مقدار اعشاری رد و به 422 تبدیل می‌شود.
/// فقط روی ویژگی‌های پولی با <see cref="RialAttribute"/> اعمال می‌شود تا «تعداد» و «درصد» اعشاری بمانند.
/// </summary>
public sealed class RialConverter : JsonConverter<decimal>
{
    public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number)
            throw new JsonException("مبلغ باید عدد باشد.");

        var value = reader.GetDecimal();
        if (value != decimal.Truncate(value))
            throw new JsonException("مبلغ باید عدد صحیح ریال باشد و اعشار ندارد.");

        return value;
    }

    public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options)
    {
        if (value == decimal.Truncate(value))
            writer.WriteNumberValue(decimal.ToInt64(value));
        else
            writer.WriteNumberValue(value);
    }
}

/// <summary>نسخهٔ تهی‌پذیر همان تبدیل؛ <c>null</c> به‌صورت JSON null نوشته می‌شود.</summary>
public sealed class RialNullableConverter : JsonConverter<decimal?>
{
    public override decimal? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;

        if (reader.TokenType != JsonTokenType.Number)
            throw new JsonException("مبلغ باید عدد باشد.");

        var value = reader.GetDecimal();
        if (value != decimal.Truncate(value))
            throw new JsonException("مبلغ باید عدد صحیح ریال باشد و اعشار ندارد.");

        return value;
    }

    public override void Write(Utf8JsonWriter writer, decimal? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        if (value.Value == decimal.Truncate(value.Value))
            writer.WriteNumberValue(decimal.ToInt64(value.Value));
        else
            writer.WriteNumberValue(value.Value);
    }
}

/// <summary>مبلغ پولی را با <see cref="RialConverter"/> علامت می‌زند.</summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class RialAttribute : JsonConverterAttribute
{
    public override JsonConverter CreateConverter(Type typeToConvert) =>
        typeToConvert == typeof(decimal?) ? new RialNullableConverter() : new RialConverter();
}

/// <summary>
/// ویژگی‌های <see cref="decimal"/>ای که پول نیستند: تعدادها و درصدها می‌توانند اعشاری بمانند.
/// بقیهٔ ویژگی‌های decimal پول‌اند و با <see cref="RialConverter"/> سریال می‌شوند.
/// </summary>
public static class RialJsonConvention
{
    private static readonly HashSet<string> NonMoneyDecimals = new(StringComparer.OrdinalIgnoreCase)
    {
        "quantity",
        "quantitySold",
        "initialQuantity",
        "addedQuantity",
        "availableQuantity",
        "minimumStock",
        "returnedQuantity",
        "discountPercentage",
        "commissionRate",
        "vatRate",
        "numberValue",
        "lengthCm",
        "widthCm",
        "heightCm",
        "minNumber",
        "maxNumber",
        "minQuantity",
        "percentageDelta",
        "deltaQuantity"
    };

    public static void Apply(JsonTypeInfo typeInfo)
    {
        if (typeInfo.Kind != JsonTypeInfoKind.Object)
            return;

        foreach (var property in typeInfo.Properties)
        {
            if (!IsMoneyDecimal(property))
                continue;

            property.CustomConverter = property.PropertyType == typeof(decimal?)
                ? new RialNullableConverter()
                : new RialConverter();
        }
    }

    /// <summary>آیا این ویژگی مبلغ ریالی است (نه تعداد یا درصد)؟</summary>
    public static bool IsMoneyDecimal(JsonPropertyInfo property) =>
        (property.PropertyType == typeof(decimal) || property.PropertyType == typeof(decimal?))
        && !NonMoneyDecimals.Contains(property.Name);
}