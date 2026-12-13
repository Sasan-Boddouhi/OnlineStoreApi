using Application.Common.Specifications;
using Application.Entities;
using Application.Interfaces;
using Application.Options;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// M7.7 / F-42 — پاک‌سازی توکن‌های تازه‌سازی منقضی و لغوشده، نشست‌های منقضی/بسته، و کدهای OTP قدیمی.
/// </summary>
public sealed class TokenSessionCleaner : ITokenSessionCleaner
{
    public static readonly TimeSpan TokenAndSessionRetention = TimeSpan.FromDays(30);
    public static readonly TimeSpan OtpRetention = TimeSpan.FromDays(2);

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;
    private readonly UserSessionOptions _sessionOptions;
    private readonly ILogger<TokenSessionCleaner> _logger;

    public TokenSessionCleaner(
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        IOptions<UserSessionOptions> sessionOptions,
        ILogger<TokenSessionCleaner> logger)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
        _sessionOptions = sessionOptions.Value;
        _logger = logger;
    }

    public async Task<int> PurgeExpiredTokensAsync(CancellationToken cancellationToken = default)
    {
        var threshold = _timeProvider.GetUtcNow().UtcDateTime.Subtract(TokenAndSessionRetention);
        var tokenRepo = _unitOfWork.Repository<RefreshTokenEntity>();

        var staleTokens = await tokenRepo.ListAsync(
            new Spec<RefreshTokenEntity>()
                .Where(t => t.ExpiryDate < threshold
                            || (t.IsRevoked && (t.RevokedAtUtc ?? t.CreatedAt) < threshold))
                .AsTracking(),
            cancellationToken);

        if (staleTokens.Count == 0)
            return 0;

        await BreakReplacementLinksAsync(tokenRepo, staleTokens, cancellationToken);

        tokenRepo.DeleteRange(staleTokens);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("TokenSessionCleaner purged {Count} expired/revoked refresh tokens.", staleTokens.Count);
        return staleTokens.Count;
    }

    public async Task<int> PurgeExpiredSessionsAsync(CancellationToken cancellationToken = default)
    {
        var threshold = _timeProvider.GetUtcNow().UtcDateTime.Subtract(TokenAndSessionRetention);
        var idleThreshold = threshold.Subtract(_sessionOptions.IdleTimeout);
        var sessionRepo = _unitOfWork.Repository<UserSession>();

        var staleSessions = await sessionRepo.ListAsync(
            new Spec<UserSession>()
                .Where(s => s.AbsoluteExpiryUtc < threshold
                            || s.LastActivityUtc < idleThreshold
                            || (s.Status != UserSession.SessionStatus.Active
                                && (s.RevokedAtUtc ?? s.LastActivityUtc) < threshold))
                .AsTracking(),
            cancellationToken);

        if (staleSessions.Count == 0)
            return 0;

        var tokenRepo = _unitOfWork.Repository<RefreshTokenEntity>();
        var staleSessionIds = staleSessions.Select(s => s.Id).ToHashSet();
        await BreakReplacementLinksForSessionsAsync(tokenRepo, staleSessionIds, cancellationToken);

        sessionRepo.DeleteRange(staleSessions);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("TokenSessionCleaner purged {Count} expired/revoked user sessions.", staleSessions.Count);
        return staleSessions.Count;
    }

    public async Task<int> PurgeExpiredOtpCodesAsync(CancellationToken cancellationToken = default)
    {
        var threshold = _timeProvider.GetUtcNow().UtcDateTime.Subtract(OtpRetention);
        var otpRepo = _unitOfWork.Repository<OtpCode>();

        var staleCodes = await otpRepo.ListAsync(
            new Spec<OtpCode>()
                .Where(o => o.CreatedAtUtc < threshold)
                .AsTracking(),
            cancellationToken);

        if (staleCodes.Count == 0)
            return 0;

        otpRepo.DeleteRange(staleCodes);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("TokenSessionCleaner purged {Count} old OTP codes.", staleCodes.Count);
        return staleCodes.Count;
    }

    private async Task BreakReplacementLinksAsync(
        IGenericRepository<RefreshTokenEntity> tokenRepo,
        IReadOnlyList<RefreshTokenEntity> staleTokens,
        CancellationToken cancellationToken)
    {
        var changed = false;

        foreach (var token in staleTokens)
        {
            if (token.ReplacedByTokenId is not null)
            {
                token.ReplacedByTokenId = null;
                changed = true;
            }
        }

        var staleIds = staleTokens.Where(t => t.Id != 0).Select(t => t.Id).ToHashSet();
        if (staleIds.Count > 0)
        {
            var incomingLinks = await tokenRepo.ListAsync(
                new Spec<RefreshTokenEntity>()
                    .Where(t => t.ReplacedByTokenId != null && staleIds.Contains(t.ReplacedByTokenId.Value))
                    .AsTracking(),
                cancellationToken);

            if (incomingLinks is not null)
            {
                foreach (var linking in incomingLinks)
                {
                    linking.ReplacedByTokenId = null;
                    changed = true;
                }
            }
        }

        if (changed)
            await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task BreakReplacementLinksForSessionsAsync(
        IGenericRepository<RefreshTokenEntity> tokenRepo,
        HashSet<Guid> staleSessionIds,
        CancellationToken cancellationToken)
    {
        var linkedTokens = await tokenRepo.ListAsync(
            new Spec<RefreshTokenEntity>()
                .Where(t => t.ReplacedByTokenId != null
                            && (staleSessionIds.Contains(t.SessionId)
                                || (t.ReplacedByToken != null && staleSessionIds.Contains(t.ReplacedByToken.SessionId))))
                .AsTracking(),
            cancellationToken);

        if (linkedTokens is null || linkedTokens.Count == 0)
            return;

        foreach (var token in linkedTokens)
            token.ReplacedByTokenId = null;

        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }
}
