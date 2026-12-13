using Application.Common.Specifications;
using Application.Entities;
using Application.Interfaces;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// M7.7 / F-42 — حذف سبدهای خرید مهمان بدون فعالیت طی ۷ روز گذشته.
/// سبدهای مهمانی که دست‌کم یک قلمشان ظرف ۷ روز گذشته افزوده یا ویرایش شده باشد نگه داشته می‌شوند،
/// چون تغییر اقلام لزوماً ستون <c>Cart.ModifiedOn</c> را به‌روز نمی‌کند.
/// </summary>
public sealed class GuestCartCleaner : IGuestCartCleaner
{
    public static readonly TimeSpan RetentionPeriod = TimeSpan.FromDays(7);

    private readonly IUnitOfWork _unitOfWork;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<GuestCartCleaner> _logger;

    public GuestCartCleaner(
        IUnitOfWork unitOfWork,
        TimeProvider timeProvider,
        ILogger<GuestCartCleaner> logger)
    {
        _unitOfWork = unitOfWork;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<int> CleanAsync(CancellationToken cancellationToken = default)
    {
        var threshold = _timeProvider.GetUtcNow().UtcDateTime.Subtract(RetentionPeriod);

        var staleCarts = await _unitOfWork.Repository<Cart>()
            .ListAsync(
                new Spec<Cart>()
                    .Where(c => c.UserId == null
                                && c.ModifiedOn < threshold
                                && !c.Items.Any(i => i.ModifiedOn >= threshold || i.AddedAt >= threshold))
                    .Include(c => c.Items)
                    .AsTracking(),
                cancellationToken);

        if (staleCarts.Count == 0)
            return 0;

        _unitOfWork.Repository<Cart>().DeleteRange(staleCarts);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation("GuestCartCleaner deleted {Count} stale guest carts.", staleCarts.Count);
        return staleCarts.Count;
    }
}
