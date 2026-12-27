using System.Text.Json;
using System.Text.Json.Serialization;

namespace OnlineStore.Tests.Integration;

/// <summary>
/// Batch 55: پاسخ‌های API enumها را رشته‌ای می‌نویسند؛ سریال‌ساز پیش‌فرض HttpClient همین تبدیل را ندارد.
/// تست‌های HTTP از این گزینه‌ها برای خواندن/نوشتن بدنه استفاده می‌کنند.
/// </summary>
public static class TestJson
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        return options;
    }
}