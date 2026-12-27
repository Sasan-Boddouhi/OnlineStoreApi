using Application.Options;
using Microsoft.Extensions.Options;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace Online_Store_Application.Middleware;

/// <summary>
/// Batch 56 (SEC-13/16): وقتی <c>ClientApps:Bff:Secret</c> تنظیم شده باشد، آدرس‌های X-Forwarded-For فقط از
/// درخواستی پذیرفته می‌شوند که هدر راز BFF را داشته باشد. درخواست بدون راز، هدرهای فورواردی‌اش حذف می‌شوند تا
/// ForwardedHeadersMiddleware آن را از IP واقعی BFF ببیند (همهٔ کاربران آن BFF یک سبد می‌شوند، نه سبد جعلی).
/// باید پیش از <c>UseTrustedForwardedHeaders</c> اجرا شود.
/// </summary>
public sealed class BffTrustMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ClientAppsOptions _options;
    private readonly ForwardedHeadersSettings _forwarded;
    private readonly ILogger<BffTrustMiddleware> _logger;

    public BffTrustMiddleware(
        RequestDelegate next,
        IOptions<ClientAppsOptions> options,
        IOptions<ForwardedHeadersSettings> forwarded,
        ILogger<BffTrustMiddleware> logger)
    {
        _next = next;
        _options = options.Value;
        _forwarded = forwarded.Value;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var bff = _options.Bff;
        if (!string.IsNullOrWhiteSpace(bff.Secret) && IsFromBff(context.Connection.RemoteIpAddress, bff))
        {
            var provided = context.Request.Headers[bff.HeaderName].ToString();
            if (!SecretEquals(provided, bff.Secret))
            {
                _logger.LogWarning(
                    "Request from BFF {Peer} without a valid {Header}; its forwarded address headers are ignored.",
                    context.Connection.RemoteIpAddress, bff.HeaderName);

                context.Request.Headers.Remove("X-Forwarded-For");
                context.Request.Headers.Remove("X-Forwarded-Proto");
                context.Request.Headers.Remove("X-Forwarded-Host");
            }
        }

        await _next(context);
    }

    private bool IsFromBff(IPAddress? peer, BffOptions bff)
    {
        if (peer is null)
            return false;

        if (peer.IsIPv4MappedToIPv6)
            peer = peer.MapToIPv4();

        var explicitAddresses = (bff.TrustedProxies ?? Array.Empty<string>())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Select(v => v.Trim())
            .ToList();

        if (explicitAddresses.Count > 0)
        {
            return explicitAddresses.Any(a =>
                (IPAddress.TryParse(a, out var address) && address.Equals(peer))
                || (System.Net.IPNetwork.TryParse(a, out var network) && network.Contains(peer)));
        }

        // بدون فهرست صریح: هر پروکسی مورد اعتماد ForwardedHeaders یک BFF است (استقرار تک‌BFF).
        if (_forwarded.ConfiguredProxies.Any(p => IPAddress.TryParse(p, out var address) && address.Equals(peer)))
            return true;

        return _forwarded.ConfiguredNetworks.Any(n =>
            System.Net.IPNetwork.TryParse(n, out var network) && network.Contains(peer));
    }

    private static bool SecretEquals(string? provided, string expected)
    {
        if (string.IsNullOrEmpty(provided))
            return false;

        var left = Encoding.UTF8.GetBytes(provided);
        var right = Encoding.UTF8.GetBytes(expected);
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }
}