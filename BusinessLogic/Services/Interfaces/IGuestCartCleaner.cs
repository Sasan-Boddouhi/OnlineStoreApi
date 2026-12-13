namespace BusinessLogic.Services.Interfaces;

/// <summary>
/// پاک‌سازی سبدهای خرید مهمانِ بدون فعالیت طی بازهٔ نگهداری (بر اساس آخرین تغییر اقلام یا سبد).
/// </summary>
public interface IGuestCartCleaner
{
    Task<int> CleanAsync(CancellationToken cancellationToken = default);
}
