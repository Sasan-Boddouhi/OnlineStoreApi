using Application.Common.Helpers;
using Application.Options;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Online_Store_Application.Extensions;
using System.Text.Json;

namespace Online_Store_Application.Middleware;

/// <summary>
/// Batch 47 (SEC-03): کلید limiter ورود (IP، شماره) است. شماره فقط در بدنهٔ درخواست است و limiter به مدل مقیدشده دسترسی ندارد،
/// پس این middleware پیش از <c>UseRateLimiter</c> بدنهٔ درخواست ورود را می‌خواند و شکل استاندارد شماره (نرمال‌ساز مشترک،
/// Batch 48b) را در <see cref="HttpContext.Items"/> می‌گذارد. بدنه پیش از این بافر شده و جریان به ابتدا برمی‌گردد، پس MVC آن را
/// دست‌نخورده می‌خواند. بدنهٔ بزرگ، غیر JSON یا بدون شماره به کلید خالی می‌رسد (سهمیهٔ مشترک برای همان IP).
/// <para>
/// سقف کل ورود هر IP (<c>RateLimiting:LoginPerIp</c>) هم همین‌جا سنجیده می‌شود، چون ASP.NET روی یک endpoint فقط یک
/// سیاست محدودیت نرخ اجرا می‌کند؛ پاسخ رد شده همان 429 استاندارد limiter است.
/// </para>
/// </summary>
public sealed class LoginPhonePartitionMiddleware
{
    private const string ItemKey = "Batch47.LoginPhonePartition";
    private const long MaxBodyBytes = 64 * 1024;

    private readonly RequestDelegate _next;

    public LoginPhonePartitionMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(
        HttpContext context,
        IOptions<RateLimitingOptions> rateLimiting,
        LoginRequestCounter requestCounter)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName
            == RateLimitPolicies.Login)
        {
            var clientIp = context.GetClientIpAddress() ?? "unknown";
            var retryAfter = requestCounter.TryAcquire(clientIp, rateLimiting.Value.LoginPerIp);
            if (retryAfter is not null)
            {
                await RateLimitingExtensions.WriteRejectionAsync(
                    context, retryAfter.Value, RateLimitPolicies.Login, context.RequestAborted);
                return;
            }

            context.Items[ItemKey] = await ReadPhoneAsync(context.Request, context.RequestAborted);
        }

        await _next(context);
    }

    /// <summary>شکل استاندارد شمارهٔ بدنهٔ ورود؛ رشتهٔ خالی اگر خوانده نشد (هر حالت یکسان با ناموجود رفتار می‌شود).</summary>
    public static string PhoneOf(HttpContext context) =>
        context.Items.TryGetValue(ItemKey, out var value) && value is string phone ? phone : string.Empty;

    private static async Task<string> ReadPhoneAsync(HttpRequest request, CancellationToken ct)
    {
        try
        {
            if (!request.Method.Equals(HttpMethods.Post, StringComparison.OrdinalIgnoreCase)
                || request.ContentLength > MaxBodyBytes)
                return string.Empty;

            request.EnableBuffering();
            var position = request.Body.CanSeek ? request.Body.Position : 0;
            if (request.Body.CanSeek)
                request.Body.Position = 0;

            string? raw = null;
            using (var document = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct))
            {
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    // Phase 17 (Batch 112): بدون break تا در صورت کلید تکراری، آخرین کلید (هم‌سو با System.Text.Json) ملاک باشد.
                    if (string.Equals(property.Name, "phoneNumber", StringComparison.OrdinalIgnoreCase)
                        && property.Value.ValueKind == JsonValueKind.String)
                    {
                        raw = property.Value.GetString();
                    }
                }
            }

            if (request.Body.CanSeek)
                request.Body.Position = position;

            return raw is null ? string.Empty : IranianPhoneNumber.NormalizeOrNull(raw) ?? raw.Trim();
        }
        catch (Exception ex) when (ex is JsonException or IOException or InvalidOperationException)
        {
            // بدنهٔ نامعتبر را اعتبارسنجی MVC خودش پاسخ می‌دهد؛ اینجا فقط کلید سهمیه در دسترس نیست.
            if (request.Body.CanSeek)
                request.Body.Position = 0;
            return string.Empty;
        }
    }
}