using Application.Exceptions;
using Application.Options;
using Microsoft.Extensions.Options;

namespace Online_Store_Application.Middleware;

/// <summary>
/// Batch 56 (SEC-17، CEO-06): هدرهای <c>X-Client-Platform</c>/<c>X-App-Version</c> را می‌خواند و اگر نسخه
/// پایین‌تر از کمینهٔ تنظیم‌شده باشد با 426 <c>APP_UPDATE_REQUIRED</c> پاسخ می‌دهد. کلاینت بدون هدر یا با
/// نسخهٔ نامعتبر مسدود نمی‌شود (کلاینت‌های قدیمی که این هدرها را نمی‌فرستند). مسیر <c>app/config</c> مستثناست
/// تا اپ قدیمی بتواند آدرس به‌روزرسانی را بگیرد.
/// </summary>
public sealed class AppVersionMiddleware
{
    public const string PlatformHeader = "X-Client-Platform";
    public const string VersionHeader = "X-App-Version";

    private readonly RequestDelegate _next;
    private readonly ClientAppsOptions _options;

    public AppVersionMiddleware(RequestDelegate next, IOptions<ClientAppsOptions> options)
    {
        _next = next;
        _options = options.Value;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!IsConfigEndpoint(context.Request.Path))
        {
            var platform = context.Request.Headers[PlatformHeader].ToString().Trim().ToLowerInvariant();
            var versionText = context.Request.Headers[VersionHeader].ToString().Trim();
            var minimum = MinimumFor(platform);

            if (!string.IsNullOrWhiteSpace(minimum)
                && TryParseVersion(versionText, out var current)
                && TryParseVersion(minimum, out var required)
                && Normalize(current) < Normalize(required))
            {
                throw new UpgradeRequiredException(ErrorCodes.AppUpdateRequired);
            }
        }

        await _next(context);
    }

    private string? MinimumFor(string platform) => platform switch
    {
        "web" => _options.MinimumWebVersion,
        "android" => _options.MinimumAndroidVersion,
        "ios" => _options.MinimumIosVersion,
        _ => null
    };

    private static bool TryParseVersion(string? text, out Version version)
        => Version.TryParse(text, out version!) && version!.Major >= 0;

    /// <summary>«1.0» و «1.0.0» یکسان مقایسه شوند (اجزای غایب صفر می‌شوند).</summary>
    private static Version Normalize(Version version)
        => new(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));

    private static bool IsConfigEndpoint(PathString path)
        => path.Value?.EndsWith("/app/config", StringComparison.OrdinalIgnoreCase) == true;
}