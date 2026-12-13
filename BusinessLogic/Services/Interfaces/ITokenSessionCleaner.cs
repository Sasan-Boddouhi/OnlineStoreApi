namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// پاک‌سازی دوره‌ای توکن‌های تازه‌سازی منقضی/لغوشده، نشست‌های کهنه و کدهای OTP منقضی.
/// </summary>
public interface ITokenSessionCleaner
{
    Task<int> PurgeExpiredTokensAsync(CancellationToken cancellationToken = default);

    Task<int> PurgeExpiredSessionsAsync(CancellationToken cancellationToken = default);

    Task<int> PurgeExpiredOtpCodesAsync(CancellationToken cancellationToken = default);
}
