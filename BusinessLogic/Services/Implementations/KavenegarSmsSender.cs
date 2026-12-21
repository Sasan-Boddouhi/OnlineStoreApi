using Application.Common.Helpers;
using Application.Exceptions;
using Application.Interfaces;
using Application.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Phase 17 (Batch 112): آداپتور واقعی ارسال پیامک از طریق REST API کاوه‌نگار (Kavenegar).
/// کلید API و متن پیامک (حاوی OTP) هرگز در لاگ نوشته نمی‌شوند.
/// </summary>
public sealed class KavenegarSmsSender : ISmsSender
{
    public const string HttpClientName = "KavenegarSms";

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly SmsOptions _options;
    private readonly ILogger<KavenegarSmsSender> _logger;

    public KavenegarSmsSender(
        IHttpClientFactory httpClientFactory,
        IOptions<SmsOptions> options,
        ILogger<KavenegarSmsSender> logger)
    {
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
        _logger = logger;
    }

    public bool IsRealProvider => true;

    public async Task SendAsync(SmsMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var apiKey = _options.ApiKey?.Trim();
        if (string.IsNullOrEmpty(apiKey))
            throw new ServiceUnavailableException(ErrorCodes.OtpSendUnavailable.Message, ErrorCodes.OtpSendUnavailable.Code, 30);

        var baseUrl = string.IsNullOrWhiteSpace(_options.BaseUrl)
            ? "https://api.kavenegar.com"
            : _options.BaseUrl.TrimEnd('/');

        var requestUri = $"{baseUrl}/v1/{Uri.EscapeDataString(apiKey)}/sms/send.json";

        var form = new List<KeyValuePair<string, string>>
        {
            new("receptor", message.PhoneNumber),
            new("message", message.Text)
        };

        if (!string.IsNullOrWhiteSpace(_options.SenderLine))
            form.Add(new("sender", _options.SenderLine.Trim()));

        try
        {
            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var content = new FormUrlEncodedContent(form);
            using var response = await client.PostAsync(requestUri, content, cancellationToken);

            var payload = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode || !IsKavenegarSuccess(payload))
            {
                _logger.LogError(
                    "Kavenegar SMS delivery failed for {PhoneNumber} (HTTP {StatusCode}).",
                    IranianPhoneNumber.Mask(message.PhoneNumber),
                    (int)response.StatusCode);

                throw new ServiceUnavailableException(
                    ErrorCodes.OtpSendUnavailable.Message,
                    ErrorCodes.OtpSendUnavailable.Code,
                    30);
            }
        }
        catch (ServiceUnavailableException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Kavenegar SMS transport error for {PhoneNumber}.",
                IranianPhoneNumber.Mask(message.PhoneNumber));

            throw new ServiceUnavailableException(
                ErrorCodes.OtpSendUnavailable.Message,
                ErrorCodes.OtpSendUnavailable.Code,
                30);
        }
    }

    private static bool IsKavenegarSuccess(string payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(payload);
            if (doc.RootElement.TryGetProperty("return", out var ret)
                && ret.TryGetProperty("status", out var status)
                && status.ValueKind == JsonValueKind.Number
                && status.TryGetInt32(out var code))
            {
                return code == 200;
            }
        }
        catch (JsonException)
        {
            // پاسخ غیر JSON از درگاه پیامک خطا تلقی می‌شود.
        }

        return false;
    }
}