using Application.Exceptions;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace Online_Store_Application.Middleware;

/// <summary>
/// N14: بدنهٔ JSON عمیق‌تر از <see cref="MaxDepth"/> پیش از رسیدن به MVC با 422 و ProblemDetails رد می‌شود.
/// Batch 55: این پیش‌بررسی با <see cref="Utf8JsonReader"/> انجام می‌شود؛ دیگر وابستگی به Newtonsoft وجود ندارد.
/// JSON خراب (نه عمیق) دست‌نخورده به MVC می‌رسد تا همان پاسخ همیشگی بدنهٔ نامعتبر را بگیرد.
/// </summary>
public sealed class JsonDepthGuardMiddleware
{
    /// <summary>هم‌سقف با <c>JsonSerializerOptions.MaxDepth</c> در Program.cs.</summary>
    public const int MaxDepth = 64;

    /// <summary>Phase 17 (Batch 112): سقف اندازهٔ بدنهٔ JSON برای جلوگیری از DoS حافظه پیش از احراز هویت (۱ مگابایت).</summary>
    public const int MaxJsonBodyBytes = 1 * 1024 * 1024;

    /// <summary>سقف قاری برای اینکه خودِ <see cref="Utf8JsonReader"/> پیش از تشخیص ما پرتاب نکند.</summary>
    private const int ReaderMaxDepth = 256;

    private static readonly JsonSerializerOptions ProblemJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    private readonly RequestDelegate _next;

    public JsonDepthGuardMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (HasJsonBody(request))
        {
            if (request.ContentLength is > MaxJsonBodyBytes)
            {
                await WritePayloadTooLargeAsync(context);
                return;
            }

            var buffer = new MemoryStream(request.ContentLength is > 0 and <= MaxJsonBodyBytes ? (int)request.ContentLength.Value : 0);
            try
            {
                var chunk = new byte[8192];
                int read;
                while ((read = await request.Body.ReadAsync(chunk, context.RequestAborted)) > 0)
                {
                    if (buffer.Length + read > MaxJsonBodyBytes)
                    {
                        await buffer.DisposeAsync();
                        await WritePayloadTooLargeAsync(context);
                        return;
                    }

                    await buffer.WriteAsync(chunk.AsMemory(0, read), context.RequestAborted);
                }

                if (ExceedsMaxDepth(buffer))
                {
                    await buffer.DisposeAsync();
                    await WriteRejectionAsync(context);
                    return;
                }

                buffer.Position = 0;
                request.Body = buffer;
                context.Response.RegisterForDispose(buffer);
            }
            catch
            {
                await buffer.DisposeAsync();
                throw;
            }
        }

        await _next(context);
    }

    private static bool HasJsonBody(HttpRequest request) =>
        (request.ContentLength is null or > 0)
        && request.ContentType is { } contentType
        && contentType.Contains("json", StringComparison.OrdinalIgnoreCase);

    private static bool ExceedsMaxDepth(MemoryStream buffer)
    {
        ReadOnlySpan<byte> span = buffer.TryGetBuffer(out var segment)
            ? segment.AsSpan()
            : buffer.ToArray();
        return ExceedsMaxDepth(span);
    }

    private static bool ExceedsMaxDepth(ReadOnlySpan<byte> body)
    {
        var reader = new Utf8JsonReader(body, new JsonReaderOptions { MaxDepth = ReaderMaxDepth });
        try
        {
            while (reader.Read())
            {
                // Depth یک StartObject/StartArray شمارندهٔ صفرپایهٔ همان سطح است؛ سطح 65 یعنی CurrentDepth = 64.
                if ((reader.TokenType == JsonTokenType.StartObject || reader.TokenType == JsonTokenType.StartArray)
                    && reader.CurrentDepth >= MaxDepth)
                    return true;
            }
        }
        catch (JsonException)
        {
            // JSON خراب است نه عمیق؛ همان پاسخ همیشگی MVC برای بدنهٔ نامعتبر.
        }

        return false;
    }

    private static async Task WriteRejectionAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        context.Response.ContentType = "application/problem+json";

        var problem = new ProblemDetails
        {
            Type = ErrorCodes.TypeUri(ErrorCodes.ValidationError.Code),
            Status = StatusCodes.Status422UnprocessableEntity,
            Title = "Validation Error",
            Detail = ErrorCodes.ValidationError.Message,
            Instance = context.Request.Path
        };
        problem.Extensions["code"] = ErrorCodes.ValidationError.Code;
        problem.Extensions["traceId"] = context.TraceIdentifier;

        await context.Response.WriteAsync(JsonSerializer.Serialize(problem, ProblemJson));
    }

    private static async Task WritePayloadTooLargeAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        context.Response.ContentType = "application/problem+json";

        var problem = new ProblemDetails
        {
            Type = ErrorCodes.TypeUri(ErrorCodes.ValidationError.Code),
            Status = StatusCodes.Status413PayloadTooLarge,
            Title = "Payload Too Large",
            Detail = $"حجم بدنهٔ JSON نباید از {MaxJsonBodyBytes / 1024 / 1024} مگابایت بیشتر باشد.",
            Instance = context.Request.Path
        };
        problem.Extensions["code"] = ErrorCodes.ValidationError.Code;
        problem.Extensions["traceId"] = context.TraceIdentifier;

        await context.Response.WriteAsync(JsonSerializer.Serialize(problem, ProblemJson));
    }
}