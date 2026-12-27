using Application.Entities;
using Application.Interfaces;
using Application.Interfaces.Security;
using Microsoft.EntityFrameworkCore;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 87 (FP 27) — اعتبارسنجی توکن با یک کوئری پیش‌بینی‌شده (<c>UserSession</c> فعال + <c>User.SecurityStamp</c>)
/// و کش ۴۵ ثانیه‌ای به کلید شناسهٔ نشست. پاسخ‌های نامعتبر هرگز کش نمی‌شوند تا پس از ابطال یا بازنشانی،
/// رد/پذیرش بلافاصله دقیق باشد.
/// </summary>
public sealed class TokenValidationService : ITokenValidationService
{
    public static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(45);

    private readonly IUnitOfWork _unitOfWork;
    private readonly ICacheService? _cacheService;
    private readonly TimeProvider _timeProvider;

    public TokenValidationService(
        IUnitOfWork unitOfWork,
        ICacheService? cacheService = null,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _cacheService = cacheService;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<bool> IsSessionValidAsync(int userId, Guid sessionId, string securityStamp, CancellationToken ct = default)
    {
        if (userId <= 0 || sessionId == Guid.Empty || string.IsNullOrEmpty(securityStamp))
            return false;

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var cacheKey = SessionCacheKey(sessionId);

        if (_cacheService is not null)
        {
            var cached = await _cacheService.GetAsync<CachedSessionValidation>(cacheKey, ct);
            if (cached is not null && cached.ExpiresAtUtc > now)
            {
                return cached.UserId == userId
                       && string.Equals(cached.SecurityStamp, securityStamp, StringComparison.Ordinal);
            }
        }

        // یک کوئری پیش‌بینی‌شده به‌جای دو کوئری جداگانه (AnyAsync روی UserSession + بارگذاری کامل User).
        // Phase 17 (Batch 112): کنترل صریح IsActive، !IsSystem و AbsoluteExpiryUtc > now و سقف TTL کش تا انقضای نشست.
        var projected = await _unitOfWork.Repository<UserSession>()
            .Query()
            .AsNoTracking()
            .Where(s => s.Id == sessionId
                        && s.UserId == userId
                        && s.Status == UserSession.SessionStatus.Active
                        && s.AbsoluteExpiryUtc > now
                        && s.User.IsActive
                        && !s.User.IsSystem)
            .Select(s => new { s.UserId, s.User.SecurityStamp, s.AbsoluteExpiryUtc })
            .FirstOrDefaultAsync(ct);

        if (projected is null)
            return false;

        if (_cacheService is not null)
        {
            var remaining = projected.AbsoluteExpiryUtc - now;
            var ttl = remaining < CacheTtl ? remaining : CacheTtl;
            if (ttl > TimeSpan.Zero)
            {
                var entry = new CachedSessionValidation(projected.UserId, projected.SecurityStamp, now.Add(ttl));
                await _cacheService.SetAsync(cacheKey, entry, ttl, ct);
            }
        }

        return string.Equals(projected.SecurityStamp, securityStamp, StringComparison.Ordinal);
    }

    public async Task InvalidateSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        if (_cacheService is null || sessionId == Guid.Empty)
            return;

        await _cacheService.RemoveAsync(SessionCacheKey(sessionId), ct);
    }

    public async Task InvalidateSessionsAsync(IEnumerable<Guid> sessionIds, CancellationToken ct = default)
    {
        if (_cacheService is null)
            return;

        foreach (var sessionId in sessionIds.Distinct())
        {
            if (sessionId != Guid.Empty)
                await _cacheService.RemoveAsync(SessionCacheKey(sessionId), ct);
        }
    }

    public async Task InvalidateUserSessionsAsync(int userId, CancellationToken ct = default)
    {
        if (_cacheService is null || userId <= 0)
            return;

        var sessionIds = await _unitOfWork.Repository<UserSession>()
            .Query()
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .Select(s => s.Id)
            .ToListAsync(ct);

        await InvalidateSessionsAsync(sessionIds, ct);
    }

    public static string SessionCacheKey(Guid sessionId) => $"auth:session-validation:{sessionId:N}";

    public sealed record CachedSessionValidation(int UserId, string SecurityStamp, DateTime ExpiresAtUtc);
}