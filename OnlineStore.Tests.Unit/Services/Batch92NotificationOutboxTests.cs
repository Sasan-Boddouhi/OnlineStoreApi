using Application.Entities;
using Application.Interfaces;
using Application.Options;
using BusinessLogic.Services.Implementations;
using DataLayer.Context;
using DataLayer.Repositories.Implementations;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace OnlineStore.Tests.Unit.Services;

/// <summary>
/// Batch 92 (FP 38) — قالب‌های پیامک Outbox، احترام ارسال‌کننده به قفل <c>sp_getapplock</c>
/// و رفتار تلاش مجدد با عقب‌نشینی نمایی و انتقال به وضعیت Failed.
/// </summary>
public class Batch92NotificationOutboxTests
{
    private static AppDbContext CreateInMemoryContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options, Array.Empty<ISaveChangesInterceptor>());
    }

    [Fact]
    public void OutboxSmsTemplateRenderer_RendersAllFourEventTypes()
    {
        var paid = OutboxSmsTemplateRenderer.Render(
            OutboxEventTypes.OrderPaid,
            """{"orderId":1,"orderNumber":"OS00000001","amount":250000}""");
        paid.Should().Contain("OS00000001").And.Contain("250,000");

        var shipped = OutboxSmsTemplateRenderer.Render(
            OutboxEventTypes.OrderShipped,
            """{"orderId":1,"orderNumber":"OS00000001","carrierName":"Tipax","trackingNumber":"TRK-99"}""");
        shipped.Should().Contain("OS00000001").And.Contain("Tipax").And.Contain("TRK-99");

        var refund = OutboxSmsTemplateRenderer.Render(
            OutboxEventTypes.RefundConfirmed,
            """{"orderNumber":"OS00000001","amount":250000,"bankReference":"BNK-77"}""");
        refund.Should().Contain("OS00000001").And.Contain("250,000").And.Contain("BNK-77");

        var payout = OutboxSmsTemplateRenderer.Render(
            OutboxEventTypes.PayoutPaid,
            """{"netAmount":180000,"bankReference":"PAY-55"}""");
        payout.Should().Contain("180,000").And.Contain("PAY-55");
    }

    [Fact]
    public async Task OutboxDispatcher_WhenLockNotAcquired_SkipsWithoutSendingSms()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
        await using var db = CreateInMemoryContext();
        db.OutboxMessage.Add(new OutboxMessage
        {
            EventType = OutboxEventTypes.OrderPaid,
            RecipientPhone = "09123456789",
            PayloadJson = """{"orderNumber":"OS00000001","amount":100000}""",
            DeduplicationKey = "order-paid:1",
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            NextAttemptAtUtc = clock.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync();

        var smsMock = new Mock<ISmsSender>();
        var lockMock = new Mock<IOutboxDispatchLock>();
        lockMock.Setup(l => l.TryAcquireAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IAsyncDisposable?)null);

        await using var uow = new UnitOfWork(db);
        var dispatcher = new OutboxDispatcher(
            uow,
            smsMock.Object,
            lockMock.Object,
            clock,
            Options.Create(new OutboxOptions()),
            Mock.Of<ILogger<OutboxDispatcher>>());

        var sent = await dispatcher.DispatchBatchAsync();

        sent.Should().Be(0);
        smsMock.Verify(s => s.SendAsync(It.IsAny<SmsMessage>(), It.IsAny<CancellationToken>()), Times.Never);
        (await db.OutboxMessage.SingleAsync()).Status.Should().Be(OutboxMessageStatus.Pending);
    }

    [Fact]
    public async Task OutboxDispatcher_WhenSmsFails_RetriesWithBackoff_AndMarksFailedAfterMaxAttempts()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
        await using var db = CreateInMemoryContext();
        db.OutboxMessage.Add(new OutboxMessage
        {
            EventType = OutboxEventTypes.OrderPaid,
            RecipientPhone = "09123456789",
            PayloadJson = """{"orderNumber":"OS00000002","amount":150000}""",
            DeduplicationKey = "order-paid:2",
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            NextAttemptAtUtc = clock.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync();

        var smsMock = new Mock<ISmsSender>();
        smsMock.Setup(s => s.SendAsync(It.IsAny<SmsMessage>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SMS provider timeout"));

        var lockMock = new Mock<IOutboxDispatchLock>();
        lockMock.Setup(l => l.TryAcquireAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => Mock.Of<IAsyncDisposable>());

        await using var uow = new UnitOfWork(db);
        var dispatcher = new OutboxDispatcher(
            uow,
            smsMock.Object,
            lockMock.Object,
            clock,
            Options.Create(new OutboxOptions { MaxAttempts = 2 }),
            Mock.Of<ILogger<OutboxDispatcher>>());

        // Attempt 1 fails -> stays Pending with 1-minute backoff.
        (await dispatcher.DispatchBatchAsync()).Should().Be(0);
        var afterFirst = await db.OutboxMessage.AsNoTracking().SingleAsync();
        afterFirst.Status.Should().Be(OutboxMessageStatus.Pending);
        afterFirst.AttemptCount.Should().Be(1);
        afterFirst.NextAttemptAtUtc.Should().Be(clock.GetUtcNow().UtcDateTime.AddMinutes(1));
        afterFirst.LastError.Should().Contain("SMS provider timeout");

        // Immediately before backoff elapses -> not picked up.
        clock.Advance(TimeSpan.FromSeconds(30));
        (await dispatcher.DispatchBatchAsync()).Should().Be(0);
        smsMock.Verify(s => s.SendAsync(It.IsAny<SmsMessage>(), It.IsAny<CancellationToken>()), Times.Once);

        // Advance past backoff -> attempt 2 fails -> transitions to Failed (MaxAttempts = 2).
        clock.Advance(TimeSpan.FromMinutes(1));
        (await dispatcher.DispatchBatchAsync()).Should().Be(0);
        var afterSecond = await db.OutboxMessage.AsNoTracking().SingleAsync();
        afterSecond.Status.Should().Be(OutboxMessageStatus.Failed);
        afterSecond.AttemptCount.Should().Be(2);
        afterSecond.ProcessedAtUtc.Should().Be(clock.GetUtcNow().UtcDateTime);
    }
}