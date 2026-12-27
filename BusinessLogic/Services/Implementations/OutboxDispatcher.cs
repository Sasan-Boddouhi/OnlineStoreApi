using Application.Common.Helpers;
using Application.Entities;
using Application.Interfaces;
using Application.Options;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BusinessLogic.Services.Implementations;

/// <summary>
/// Batch 92 (FP 38) — ارسال پیام‌های آمادهٔ <see cref="OutboxMessage"/> از راه <see cref="ISmsSender"/>
/// زیر قفل انحصاری <see cref="IOutboxDispatchLock"/> (<c>sp_getapplock</c> روی SQL Server) تا در استقرار چند-replica
/// هر پیامک فقط از یک نمونه فرستاده شود.
/// </summary>
public sealed class OutboxDispatcher : IOutboxDispatcher
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISmsSender _smsSender;
    private readonly IOutboxDispatchLock _dispatchLock;
    private readonly TimeProvider _timeProvider;
    private readonly OutboxOptions _options;
    private readonly ILogger<OutboxDispatcher> _logger;

    public OutboxDispatcher(
        IUnitOfWork unitOfWork,
        ISmsSender smsSender,
        IOutboxDispatchLock dispatchLock,
        TimeProvider timeProvider,
        IOptions<OutboxOptions> options,
        ILogger<OutboxDispatcher> logger)
    {
        _unitOfWork = unitOfWork;
        _smsSender = smsSender;
        _dispatchLock = dispatchLock;
        _timeProvider = timeProvider;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<int> DispatchBatchAsync(CancellationToken cancellationToken = default)
    {
        await using var lease = await _dispatchLock.TryAcquireAsync(_options.AppLockResource, cancellationToken);
        if (lease is null)
        {
            _logger.LogDebug("Outbox dispatch skipped: another replica holds app lock '{Resource}'.", _options.AppLockResource);
            return 0;
        }

        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var batchSize = Math.Max(1, _options.BatchSize);

        var dueMessages = await _unitOfWork.Repository<OutboxMessage>()
            .Query()
            .AsTracking()
            .Where(m => m.Status == OutboxMessageStatus.Pending && m.NextAttemptAtUtc <= now)
            .OrderBy(m => m.OutboxMessageId)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        var sentCount = 0;

        foreach (var message in dueMessages)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var text = OutboxSmsTemplateRenderer.Render(message.EventType, message.PayloadJson);
                await _smsSender.SendAsync(new SmsMessage(message.RecipientPhone, text), cancellationToken);

                message.MarkSent(_timeProvider.GetUtcNow().UtcDateTime);
                sentCount++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var failureTime = _timeProvider.GetUtcNow().UtcDateTime;
                message.RecordFailure(ex.Message, failureTime, _options.MaxAttempts);
                _logger.LogWarning(
                    ex,
                    "Outbox message {MessageId} ({EventType}) to {Phone} failed attempt {Attempt}/{Max}.",
                    message.OutboxMessageId,
                    message.EventType,
                    IranianPhoneNumber.Mask(message.RecipientPhone),
                    message.AttemptCount,
                    _options.MaxAttempts);
            }

            _unitOfWork.Repository<OutboxMessage>().Update(message);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return sentCount;
    }
}