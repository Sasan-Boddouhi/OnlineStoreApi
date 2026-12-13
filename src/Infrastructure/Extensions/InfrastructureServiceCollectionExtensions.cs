using Application.Interfaces;
using Application.Interfaces.Security;
using Application.Options;
using Infrastructure.Caching;
using Infrastructure.Diagnostics;
using Infrastructure.Payments;
using Infrastructure.Security;
using Infrastructure.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Infrastructure.Extensions;

/// <summary>ثبت آداپتورهای زیرساختی (درگاه پرداخت، کش Redis، ذخیره‌سازی محلی، JWT، هش رمز و متریک‌ها).</summary>
public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services)
    {
        // LocalStorageService از قرارداد نام‌گذاری XService/IXService پیروی نمی‌کند، پس ثبت صریح لازم است.
        services.AddScoped<IStorageService, LocalStorageService>();

        services.AddHttpClient();

        // انتخاب درگاه در زمان اجرا از روی تنظیمات؛ FakePaymentGateway فقط در Development/Testing مجاز است (F-01).
        services.AddScoped<IPaymentGateway>(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<PaymentGatewaySettings>>().Value;
            var environment = sp.GetRequiredService<IHostEnvironment>();

            if (string.Equals(settings.Provider, "Zarinpal", StringComparison.OrdinalIgnoreCase))
            {
                return ActivatorUtilities.CreateInstance<ZarinpalPaymentGateway>(sp);
            }

            if (!ProductionConfigurationRules.AllowsFakePaymentGateway(environment.EnvironmentName))
            {
                throw new InvalidOperationException(
                    $"درگاه پرداخت «{settings.Provider}» در محیط {environment.EnvironmentName} مجاز نیست؛ فقط Zarinpal.");
            }

            return ActivatorUtilities.CreateInstance<FakePaymentGateway>(sp);
        });

        services.AddScoped<IPasswordHasher, BcryptPasswordHasher>();
        services.AddScoped<IJwtTokenService, JwtTokenService>();
        services.AddScoped<IQueryMetricsService, QueryMetricsService>();
        services.AddScoped<ICacheService, RedisCacheService>();

        return services;
    }
}
