namespace Application.Interfaces.Security;

/// <summary>
/// Batch 87 (FP 27) — اعتبارسنجی کم‌هزینهٔ توکن در یک کوئری پیش‌بینی‌شده (وضعیت نشست + SecurityStamp)
/// با کش کوتاه‌مدت (۴۵ ثانیه) به کلید شناسهٔ نشست و ابطال فوری هنگام لغو نشست یا تغییر SecurityStamp.
/// </summary>
public interface ITokenValidationService
{
    Task<bool> IsSessionValidAsync(int userId, Guid sessionId, string securityStamp, CancellationToken ct = default);

    Task InvalidateSessionAsync(Guid sessionId, CancellationToken ct = default);

    Task InvalidateSessionsAsync(IEnumerable<Guid> sessionIds, CancellationToken ct = default);

    Task InvalidateUserSessionsAsync(int userId, CancellationToken ct = default);
}
