using Application.Entities;
using System.Globalization;
using System.Text.Json;

namespace BusinessLogic.Services.Implementations;

/// <summary>Batch 92 (FP 38) — قالب‌های پیامک برای رویدادهای صف خروجی.</summary>
public static class OutboxSmsTemplateRenderer
{
    public static string Render(string eventType, string payloadJson)
    {
        using var doc = JsonDocument.Parse(payloadJson);
        var root = doc.RootElement;

        return eventType switch
        {
            OutboxEventTypes.OrderPaid => RenderOrderPaid(root),
            OutboxEventTypes.OrderShipped => RenderOrderShipped(root),
            OutboxEventTypes.RefundConfirmed => RenderRefundConfirmed(root),
            OutboxEventTypes.PayoutPaid => RenderPayoutPaid(root),
            OutboxEventTypes.StockAvailable => RenderStockAvailable(root),
            _ => throw new InvalidOperationException($"Unsupported outbox event type: '{eventType}'.")
        };
    }

    private static string RenderOrderPaid(JsonElement root)
    {
        var orderNumber = GetString(root, "orderNumber");
        var amount = GetDecimal(root, "amount");
        return $"سفارش {orderNumber} به مبلغ {FormatRial(amount)} ریال با موفقیت پرداخت شد.";
    }

    private static string RenderOrderShipped(JsonElement root)
    {
        var orderNumber = GetString(root, "orderNumber");
        var carrier = GetString(root, "carrierName");
        var tracking = GetString(root, "trackingNumber");

        if (!string.IsNullOrWhiteSpace(tracking))
        {
            var carrierPart = string.IsNullOrWhiteSpace(carrier) ? string.Empty : $" با {carrier}";
            return $"بسته سفارش {orderNumber}{carrierPart} ارسال شد. کد رهگیری: {tracking}";
        }

        return string.IsNullOrWhiteSpace(carrier)
            ? $"بسته سفارش {orderNumber} ارسال شد."
            : $"بسته سفارش {orderNumber} با {carrier} ارسال شد.";
    }

    private static string RenderRefundConfirmed(JsonElement root)
    {
        var amount = GetDecimal(root, "amount");
        var bankReference = GetString(root, "bankReference");
        var orderNumber = GetString(root, "orderNumber");

        var orderPart = string.IsNullOrWhiteSpace(orderNumber) ? string.Empty : $" سفارش {orderNumber}";
        return string.IsNullOrWhiteSpace(bankReference)
            ? $"برگشت وجه{orderPart} به مبلغ {FormatRial(amount)} ریال انجام شد."
            : $"برگشت وجه{orderPart} به مبلغ {FormatRial(amount)} ریال (مرجع بانکی: {bankReference}) انجام شد.";
    }

    private static string RenderPayoutPaid(JsonElement root)
    {
        var netAmount = GetDecimal(root, "netAmount");
        var bankReference = GetString(root, "bankReference");

        return string.IsNullOrWhiteSpace(bankReference)
            ? $"تسویه فروشنده به مبلغ {FormatRial(netAmount)} ریال واریز شد."
            : $"تسویه فروشنده به مبلغ {FormatRial(netAmount)} ریال (مرجع: {bankReference}) واریز شد.";
    }

    private static string RenderStockAvailable(JsonElement root)
    {
        var productName = GetString(root, "productName");
        var variantName = GetString(root, "variantName");
        var variantPart = string.IsNullOrWhiteSpace(variantName) || string.Equals(variantName, "Default", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : $" ({variantName})";
        return $"کالای «{productName}»{variantPart} دوباره موجود شد و هم‌اکنون قابل خرید است.";
    }

    private static string FormatRial(decimal amount)
        => amount.ToString("N0", CultureInfo.InvariantCulture);

    private static string GetString(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? string.Empty
            : string.Empty;

    private static decimal GetDecimal(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number
            ? prop.GetDecimal()
            : 0m;
}