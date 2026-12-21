using Application.Interfaces;
using DataLayer.Context;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using System.Data.Common;
using System.Threading.RateLimiting;

namespace OnlineStore.Tests.Integration.Infrastructure;

public class IntegrationTestFactory<TProgram> : WebApplicationFactory<TProgram>
    where TProgram : class
{
    private readonly DbConnection _connection = CreateInMemoryConnection();

    /// <summary>Phase 9: ساعت مشترک تست. از بیرون قابل جلو بردن است.</summary>
    public TestTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>Batch 5: درگاه پرداخت قابل برنامه‌ریزی؛ پیش‌فرض همان FakePaymentGateway. در هر تست بازنشانی می‌شود.</summary>
    public ScriptedPaymentGateway PaymentGateway { get; } = new();

    /// <summary>Batch 46: پیامک‌های OTP اینجا ضبط می‌شوند (جای فرستندهٔ لاگ‌کننده).</summary>
    public CapturingSmsSender Sms { get; } = new();

    /// <summary>تست‌هایی که انتخاب درگاه توسط خودِ برنامه را می‌سنجند، جایگزینی را خاموش می‌کنند.</summary>
    protected virtual bool UseScriptedPaymentGateway => true;

    /// <summary>Batch 46: تست‌هایی که فرستندهٔ پیامکِ خودِ برنامه (LoggingSmsSender) را می‌سنجند، جایگزینی را خاموش می‌کنند.</summary>
    protected virtual bool UseCapturingSmsSender => true;

    private static SqliteConnection CreateInMemoryConnection()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        return connection;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureAppConfiguration((context, config) =>
        {
            config.AddJsonFile("appsettings.Testing.json", optional: true);
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "THIS_IS_A_VERY_SECRET_TEST_KEY_1234567890",
                ["Jwt:Issuer"] = "OnlineStoreApi",
                ["Jwt:Audience"] = "OnlineStoreClient",
                ["Jwt:ExpireMinutes"] = "15",
                ["Redis:Configuration"] = "localhost:6379",
                ["Redis:InstanceName"] = "OnlineStore_Test:",
                ["Swagger:Enabled"] = "true",
                ["ConnectionStrings:DefaultConnection"] = "Data Source=:memory:",
                ["PaymentGatewaySettings:WebhookSecret"] = "test-webhook-secret-for-integration-tests",
                // Batch 48c: میزبان‌های مجاز تصویر خارجی در تست‌ها.
                ["ProductImages:AllowedExternalHosts:0"] = "cdn.example.test",
                ["ProductImages:AllowedExternalHosts:1"] = "images.example.test",
                // F-03: سقف‌های بزرگ تا تست‌های عادی (که همه از یک IP می‌آیند) به محدودیت نرخ نخورند.
                // سقف‌های واقعی و کوچک در RateLimitingTestFactory سنجیده می‌شوند.
                ["RateLimiting:Login:PermitLimit"] = "10000",
                ["RateLimiting:Register:PermitLimit"] = "10000",
                ["RateLimiting:Refresh:PermitLimit"] = "10000",
                ["RateLimiting:Checkout:PermitLimit"] = "10000",
                ["RateLimiting:PaymentInitiate:PermitLimit"] = "10000",
                ["RateLimiting:PaymentVerify:PermitLimit"] = "10000",
                ["RateLimiting:OtpSend:PermitLimit"] = "10000",
                ["RateLimiting:OtpVerify:PermitLimit"] = "10000",
                // Batch 46: سقف‌های OTP هر شماره برای تست‌های عادی باز است (یک شماره چند بار در یک تست ثبت‌نام می‌کند)؛
                // سقف‌های واقعی در OtpTestFactory (AuthOtpIntegrationTests) سنجیده می‌شوند.
                ["Otp:HmacKey"] = "integration-tests-otp-hmac-key-0123456789abcdef",
                ["Otp:ResendCooldownSeconds"] = "0",
                ["Otp:MaxSendsPerPhonePerHour"] = "1000",
                ["Otp:MaxSendsPerPhonePerDay"] = "1000",
                ["Otp:GlobalDailySendLimit"] = "1000000",
                // Batch 92: ارسال‌کنندهٔ پس‌زمینه در تست‌ها خاموش است تا تست‌ها IOutboxDispatcher را به‌صورت قطعی اجرا کنند.
                ["Outbox:Enabled"] = "false"
            });
        });

        builder.ConfigureServices(services =>
        {
            var dbContextDescriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(DbContextOptions<AppDbContext>));
            if (dbContextDescriptor != null) services.Remove(dbContextDescriptor);

            var appDbDescriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(AppDbContext));
            if (appDbDescriptor != null) services.Remove(appDbDescriptor);

            // Interceptor
            services.AddScoped<ISaveChangesInterceptor, SqliteRowVersionFixInterceptor>();
            services.AddScoped<ICurrentUserService, FakeCurrentUserService>();

            // ثبت دستی DbContextOptions و AppDbContext -> TestAppDbContext
            var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
            optionsBuilder.UseSqlite(_connection);
            optionsBuilder.EnableSensitiveDataLogging();
            optionsBuilder.EnableDetailedErrors();
            services.AddScoped(_ => optionsBuilder.Options);

            services.AddScoped<AppDbContext, TestAppDbContext>();

            // حذف پیاده‌سازی واقعی ICacheService (Redis)
            services.RemoveAll<ICacheService>();

            // جایگزینی با Fake برای تست (با ساعت مشترک Clock برای اعتبار TTL)
            services.AddSingleton<ICacheService>(_ => new FakeCacheService(Clock));

            // Phase 9 (R44): ساعت قابل کنترل تا job رهاشده‌ها بدون انتظار واقعی تست شود.
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            // Batch 5: درگاه پرداخت قابل برنامه‌ریزی (بدون شبکه).
            if (UseScriptedPaymentGateway)
            {
                services.RemoveAll<IPaymentGateway>();
                services.AddScoped<IPaymentGateway>(_ => PaymentGateway);
            }

            // Batch 46: پیامک‌ها ضبط می‌شوند تا تست کد را بخواند.
            if (UseCapturingSmsSender)
            {
                services.RemoveAll<ISmsSender>();
                services.AddSingleton<ISmsSender>(Sms);
            }

            services.Configure<MvcOptions>(options => options.SuppressAsyncSuffixInActionNames = false);

            // Phase 17 (Batch 112): در محیط تست SQLite اتصال SQL Server/Redis واقعی وجود ندارد؛
            // تگ ready را از آن دو برداشته و بررسی واقعی اتصال SQLite را برای /health/ready ثبت می‌کنیم
            // تا هم /health جزئیات sqlserver/redis را نگه دارد و هم /health/ready واقعی بماند.
            services.PostConfigure<HealthCheckServiceOptions>(options =>
            {
                foreach (var reg in options.Registrations)
                    reg.Tags.Remove("ready");

                options.Registrations.Add(new HealthCheckRegistration(
                    "sqlite",
                    sp => new SqliteReadinessHealthCheck(sp.GetRequiredService<IServiceScopeFactory>()),
                    HealthStatus.Unhealthy,
                    new[] { "db", "sqlite", "ready" }));
            });
        });
    }

    private sealed class SqliteReadinessHealthCheck(IServiceScopeFactory scopeFactory) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            return await db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("SQLite test database is unreachable.");
        }
    }

    public async Task InitializeDatabaseAsync()
    {
        PaymentGateway.Reset();
        Sms.Reset();

        var cache = Services.GetService<ICacheService>() as FakeCacheService;
        cache?.Clear();

        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();

        await TestDataSeed.SeedAsync(db);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        _connection?.Dispose();
    }
}