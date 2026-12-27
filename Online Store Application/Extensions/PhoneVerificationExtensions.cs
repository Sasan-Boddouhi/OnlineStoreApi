using Application.Interfaces;
using Application.Options;
using BusinessLogic.Services.Implementations;
using Microsoft.Extensions.Options;
using System.Security.Cryptography;

namespace Online_Store_Application.Extensions;

/// <summary>
/// Batch 46: اعتبارسنجی <c>Otp:*</c> هنگام راه‌اندازی. در Production کلید HMAC و یک فرستندهٔ واقعی پیامک لازم است
/// (فرستندهٔ لاگ‌کننده رد می‌شود، N9)؛ در همهٔ محیط‌ها سقف‌ها باید معقول باشند.
/// </summary>
public sealed class OtpOptionsValidator : IValidateOptions<OtpOptions>
{
    private readonly IHostEnvironment _environment;
    private readonly ISmsSender _smsSender;
    private readonly IOptions<SmsOptions> _smsOptions;

    public OtpOptionsValidator(
        IHostEnvironment environment,
        ISmsSender smsSender,
        IOptions<SmsOptions> smsOptions)
    {
        _environment = environment;
        _smsSender = smsSender;
        _smsOptions = smsOptions;
    }

    public ValidateOptionsResult Validate(string? name, OtpOptions options)
    {
        var smsReady = _smsSender.IsRealProvider || _smsOptions.Value.AllowLoggingInProduction;
        var errors = options.Validate(_environment.EnvironmentName, smsReady);
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

/// <summary>Batch 46 / Phase 17 (Batch 112): اعتبارسنجی <c>Sms:*</c> برای Logging و Kavenegar.</summary>
public sealed class SmsOptionsValidator : IValidateOptions<SmsOptions>
{
    public ValidateOptionsResult Validate(string? name, SmsOptions options)
    {
        var provider = string.IsNullOrWhiteSpace(options.Provider)
            ? SmsOptions.LoggingProvider
            : options.Provider.Trim();

        if (string.Equals(provider, SmsOptions.LoggingProvider, StringComparison.OrdinalIgnoreCase))
            return ValidateOptionsResult.Success;

        if (string.Equals(provider, SmsOptions.KavenegarProvider, StringComparison.OrdinalIgnoreCase))
        {
            var errors = new List<string>();
            if (string.IsNullOrWhiteSpace(options.ApiKey))
                errors.Add("برای Sms:Provider=Kavenegar تنظیم Sms:ApiKey الزامی است.");
            if (options.TimeoutSeconds is < 1 or > 60)
                errors.Add("Sms:TimeoutSeconds باید بین 1 و 60 ثانیه باشد.");

            return errors.Count == 0
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail(errors);
        }

        return ValidateOptionsResult.Fail(
            $"Sms:Provider «{options.Provider}» آداپتور ندارد؛ ارائه‌دهندگان پشتیبانی‌شده: {SmsOptions.LoggingProvider}، {SmsOptions.KavenegarProvider}.");
    }
}

public static class PhoneVerificationExtensions
{
    /// <summary>
    /// تنظیمات OTP و فرستندهٔ پیامک را ثبت می‌کند. بیرون از Production اگر <c>Otp:HmacKey</c> خالی باشد کلید تصادفی همین
    /// فرایند ساخته می‌شود (کدهای صادرشده با راه‌اندازی دوباره باطل می‌شوند)؛ در Production خالی بودن آن راه‌اندازی را متوقف می‌کند.
    /// </summary>
    public static IServiceCollection AddPhoneVerification(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<SmsOptions>()
            .Bind(configuration.GetSection(SmsOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<SmsOptions>, SmsOptionsValidator>();

        services.AddHttpClient(KavenegarSmsSender.HttpClientName, (sp, client) =>
        {
            var sms = sp.GetRequiredService<IOptions<SmsOptions>>().Value;
            var seconds = Math.Clamp(sms.TimeoutSeconds <= 0 ? 10 : sms.TimeoutSeconds, 1, 60);
            client.Timeout = TimeSpan.FromSeconds(seconds);
        });

        services.AddSingleton<LoggingSmsSender>();
        services.AddSingleton<KavenegarSmsSender>();
        services.AddSingleton<ISmsSender>(sp =>
        {
            var sms = sp.GetRequiredService<IOptions<SmsOptions>>().Value;
            var provider = string.IsNullOrWhiteSpace(sms.Provider) ? SmsOptions.LoggingProvider : sms.Provider.Trim();
            return string.Equals(provider, SmsOptions.KavenegarProvider, StringComparison.OrdinalIgnoreCase)
                ? sp.GetRequiredService<KavenegarSmsSender>()
                : sp.GetRequiredService<LoggingSmsSender>();
        });

        services.AddOptions<OtpOptions>()
            .Bind(configuration.GetSection(OtpOptions.SectionName))
            .PostConfigure<IHostEnvironment>((options, hostEnvironment) =>
            {
                if (string.IsNullOrEmpty(options.HmacKey)
                    && !ProductionConfigurationRules.IsProduction(hostEnvironment.EnvironmentName))
                {
                    options.HmacKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
                }
            })
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<OtpOptions>, OtpOptionsValidator>();

        return services;
    }
}