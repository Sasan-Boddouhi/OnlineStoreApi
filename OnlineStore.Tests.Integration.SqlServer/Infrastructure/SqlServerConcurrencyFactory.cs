using Application.Common.Constants;
using Application.Interfaces;
using DataLayer.Context;
using DataLayer.Repositories.Implementations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using System.Collections.Concurrent;

namespace OnlineStore.Tests.Integration.SqlServer.Infrastructure;

/// <summary>
/// Batch 88 (FP 25) — میزبان تست واقعی روی SQL Server (Testcontainers) با اجرای کامل مایگریشن‌ها،
/// <c>rowversion</c> واقعی، قفل‌های دیتابیس و ساعت قابل کنترل (<see cref="FakeTimeProvider"/>).
/// </summary>
public sealed class SqlServerConcurrencyFactory : WebApplicationFactory<Program>
{
    private readonly string _masterConnectionString;
    private readonly string _databaseName;

    public string ConnectionString { get; }
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);
    public ConcurrentScriptedPaymentGateway PaymentGateway { get; } = new();
    public AmbientCurrentUserService CurrentUser { get; } = new();

    public SqlServerConcurrencyFactory(string masterConnectionString)
    {
        _masterConnectionString = masterConnectionString;
        _databaseName = $"OnlineStore_Conc_{Guid.NewGuid():N}";
        ConnectionString = new SqlConnectionStringBuilder(masterConnectionString)
        {
            InitialCatalog = _databaseName
        }.ConnectionString;
    }

    public async Task InitializeDatabaseAsync()
    {
        await using (var conn = new SqlConnection(_masterConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE [{_databaseName}]";
            await cmd.ExecuteNonQueryAsync();
        }

        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Key"] = "THIS_IS_A_VERY_SECRET_TEST_KEY_1234567890",
                ["Jwt:Issuer"] = "OnlineStoreApi",
                ["Jwt:Audience"] = "OnlineStoreClient",
                ["Jwt:ExpireMinutes"] = "15",
                ["ConnectionStrings:DefaultConnection"] = ConnectionString,
                ["Redis:Configuration"] = "localhost:6379",
                ["Redis:InstanceName"] = "OnlineStore_SqlConc:",
                ["PaymentGatewaySettings:Provider"] = "Fake",
                ["PaymentGatewaySettings:CallbackUrl"] = "https://localhost:5173/payment/callback",
                ["PaymentGatewaySettings:EnableInquiry"] = "true",
                ["PaymentGatewaySettings:AbandonedAfterMinutes"] = "30",
                ["Otp:HmacKey"] = "sqlserver-concurrency-test-hmac-key-0123456789abcdef",
                ["Otp:ResendCooldownSeconds"] = "0",
                ["Otp:MaxSendsPerPhonePerHour"] = "1000",
                ["Otp:MaxSendsPerPhonePerDay"] = "1000",
                ["Otp:GlobalDailySendLimit"] = "1000000"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<AppDbContext>();
            services.AddDbContext<AppDbContext>((sp, options) =>
            {
                options.UseSqlServer(
                    ConnectionString,
                    sql => sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
                options.AddInterceptors(sp.GetRequiredService<AuditInterceptor>());
            });

            services.RemoveAll<ICacheService>();
            services.AddSingleton<ICacheService>(_ => new InMemoryTtlCacheService(Clock));

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            services.RemoveAll<IPaymentGateway>();
            services.AddSingleton<IPaymentGateway>(PaymentGateway);

            services.RemoveAll<ISmsSender>();
            services.AddSingleton<ISmsSender, SilentSmsSender>();

            services.RemoveAll<ICurrentUserService>();
            services.AddSingleton<ICurrentUserService>(CurrentUser);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();

        try
        {
            SqlConnection.ClearAllPools();
            await using var conn = new SqlConnection(_masterConnectionString);
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                IF DB_ID(N'{_databaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{_databaseName}];
                END
                """;
            await cmd.ExecuteNonQueryAsync();
        }
        catch
        {
            // Best-effort cleanup of temp database inside disposable container.
        }
    }
}

/// <summary>هویت کاربر جاری بر پایهٔ AsyncLocal تا کارهای هم‌زمان در تست‌ها روی هم نیفتند.</summary>
public sealed class AmbientCurrentUserService : ICurrentUserService
{
    private readonly AsyncLocal<UserIdentity?> _current = new();

    public IDisposable Use(int userId, string role, params string[] permissions)
    {
        var previous = _current.Value;
        _current.Value = new UserIdentity(userId, role, permissions);
        return new ResetScope(_current, previous);
    }

    public string GetCurrentUserName() => _current.Value is { } id ? $"User-{id.UserId}" : "Anonymous";
    public int? TryGetCurrentUserId() => _current.Value?.UserId;
    public int GetCurrentUserId() => _current.Value?.UserId ?? throw new InvalidOperationException("No ambient test user.");
    public string? GetCurrentUserRole() => _current.Value?.Role;

    public Task<bool> HasPermissionAsync(string permission, CancellationToken cancellationToken = default)
        => Task.FromResult(HasPermission(permission));

    public bool HasPermission(string permission)
    {
        var id = _current.Value;
        if (id is null) return false;
        if (string.Equals(id.Role, "Admin", StringComparison.OrdinalIgnoreCase)
            || string.Equals(id.Role, "SuperAdmin", StringComparison.OrdinalIgnoreCase))
            return true;

        return id.Permissions.Any(p =>
            string.Equals(p, permission, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p, PermissionCodes.AdminFull, StringComparison.OrdinalIgnoreCase));
    }

    private sealed record UserIdentity(int UserId, string Role, string[] Permissions);

    private sealed class ResetScope(AsyncLocal<UserIdentity?> slot, UserIdentity? previous) : IDisposable
    {
        public void Dispose() => slot.Value = previous;
    }
}

public sealed class ConcurrentScriptedPaymentGateway : IPaymentGateway
{
    private int _counter;

    public Func<string, decimal, CancellationToken, Task<PaymentVerificationResult>>? VerifyHandler { get; set; }
    public Func<string, CancellationToken, Task<PaymentInquiryResult>>? InquireHandler { get; set; }

    public Task<PaymentInitiationResult> InitiateAsync(PaymentInitiationRequest request, CancellationToken cancellationToken = default)
    {
        var authority = $"SQLAUTH-{Interlocked.Increment(ref _counter):D8}";
        return Task.FromResult(PaymentInitiationResult.Ok(authority, BuildRedirectUrl(authority)));
    }

    public Task<PaymentVerificationResult> VerifyAsync(string authority, decimal amount, CancellationToken cancellationToken = default)
    {
        if (VerifyHandler is not null)
            return VerifyHandler(authority, amount, cancellationToken);

        return Task.FromResult(PaymentVerificationResult.Verified($"REF-{authority}"));
    }

    public Task<PaymentInquiryResult> InquireAsync(string authority, CancellationToken cancellationToken = default)
    {
        if (InquireHandler is not null)
            return InquireHandler(authority, cancellationToken);

        return Task.FromResult(PaymentInquiryResult.Verified("VERIFIED"));
    }

    public string BuildRedirectUrl(string authority) => $"https://gateway.test/pay/{authority}";

    public Task<bool> RefundAsync(string authority, decimal amount, CancellationToken cancellationToken = default)
        => Task.FromResult(true);
}

public sealed class SilentSmsSender : ISmsSender
{
    public bool IsRealProvider => false;
    public Task SendAsync(SmsMessage message, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class InMemoryTtlCacheService(TimeProvider timeProvider) : ICacheService
{
    private readonly ConcurrentDictionary<string, (object Value, DateTime? ExpiresAt)> _store = new();

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) where T : class
    {
        if (_store.TryGetValue(key, out var entry))
        {
            if (entry.ExpiresAt is null || entry.ExpiresAt > timeProvider.GetUtcNow().UtcDateTime)
                return Task.FromResult(entry.Value as T);
            _store.TryRemove(key, out _);
        }
        return Task.FromResult<T?>(null);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default) where T : class
    {
        DateTime? exp = expiry.HasValue ? timeProvider.GetUtcNow().UtcDateTime.Add(expiry.Value) : null;
        _store[key] = (value, exp);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken ct = default)
    {
        _store.TryRemove(key, out _);
        return Task.CompletedTask;
    }
}