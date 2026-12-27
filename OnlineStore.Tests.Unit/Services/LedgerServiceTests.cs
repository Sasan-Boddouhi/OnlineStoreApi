using Application.Entities;
using Application.Interfaces;
using BusinessLogic.Services.Implementations;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using System.Linq.Expressions;

namespace OnlineStore.Tests.Unit.Services;

/// <summary>Batch 51 (FIN-07): دفتر متوازن، الحاقی و ریال کامل.</summary>
public class LedgerServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task PostAsync_WithUnbalancedLines_Throws()
    {
        var service = CreateService();

        var act = () => service.PostAsync(new LedgerEntry("Test", Now, new[]
        {
            new LedgerEntryLine(LedgerAccounts.GatewayClearing, 100m, 0m),
            new LedgerEntryLine(LedgerAccounts.Bank, 0m, 90m)
        }));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not balanced*");
    }

    [Fact]
    public async Task PostAsync_WithAFractionalRial_Throws()
    {
        var service = CreateService();

        var act = () => service.PostAsync(new LedgerEntry("Test", Now, new[]
        {
            new LedgerEntryLine(LedgerAccounts.GatewayClearing, 100.5m, 0m),
            new LedgerEntryLine(LedgerAccounts.Bank, 0m, 100.5m)
        }));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*fractional*");
    }

    [Fact]
    public async Task PostAsync_WithALineThatIsBothDebitAndCredit_Throws()
    {
        var service = CreateService();

        var act = () => service.PostAsync(new LedgerEntry("Test", Now, new[]
        {
            new LedgerEntryLine(LedgerAccounts.GatewayClearing, 100m, 100m),
            new LedgerEntryLine(LedgerAccounts.Bank, 100m, 100m)
        }));

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*both debit and credit*");
    }

    [Fact]
    public async Task PostAsync_WithBalancedWholeRialLines_AddsTheTransaction()
    {
        var unitOfWork = new Mock<IUnitOfWork>();
        var repository = new Mock<IGenericRepository<LedgerTransaction>>();
        repository
            .Setup(r => r.AnyAsync(It.IsAny<Expression<Func<LedgerTransaction, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        unitOfWork.Setup(u => u.Repository<LedgerTransaction>()).Returns(repository.Object);

        var service = new LedgerService(unitOfWork.Object, NullLogger<LedgerService>.Instance);
        var entry = new LedgerEntry("Test", Now, new[]
        {
            new LedgerEntryLine(LedgerAccounts.GatewayClearing, 100m, 0m),
            new LedgerEntryLine(LedgerAccounts.PlatformCommission, 0m, 100m)
        });

        var transaction = await service.PostAsync(entry);

        transaction.Should().NotBeNull();
        transaction!.Lines.Sum(l => l.Debit).Should().Be(100m);
        transaction.Lines.Sum(l => l.Credit).Should().Be(100m);
        repository.Verify(r => r.AddAsync(It.IsAny<LedgerTransaction>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task PostAsync_WhenTheSourceWasAlreadyPosted_IsIdempotent()
    {
        var unitOfWork = new Mock<IUnitOfWork>();
        var repository = new Mock<IGenericRepository<LedgerTransaction>>();
        repository
            .Setup(r => r.AnyAsync(It.IsAny<Expression<Func<LedgerTransaction, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        unitOfWork.Setup(u => u.Repository<LedgerTransaction>()).Returns(repository.Object);

        var service = new LedgerService(unitOfWork.Object, NullLogger<LedgerService>.Instance);
        var transaction = await service.PostAsync(new LedgerEntry(
            "PaymentCaptured", Now,
            new[]
            {
                new LedgerEntryLine(LedgerAccounts.GatewayClearing, 100m, 0m),
                new LedgerEntryLine(LedgerAccounts.PlatformCommission, 0m, 100m)
            },
            PaymentId: 7));

        transaction.Should().BeNull("the same (kind, source) is posted only once");
        repository.Verify(r => r.AddAsync(It.IsAny<LedgerTransaction>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AppDbContext_RejectsUpdatesAndDeletesOfLedgerRows()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"ledger-append-only-{Guid.NewGuid():N}")
            .Options;

        await using var context = new AppDbContext(options, Array.Empty<ISaveChangesInterceptor>());
        var line = new LedgerLine
        {
            Account = LedgerAccounts.GatewayClearing,
            OccurredAtUtc = Now,
            Debit = 100m
        };
        var transaction = new LedgerTransaction
        {
            Kind = "Test",
            OccurredAtUtc = Now,
            Lines = new List<LedgerLine> { line }
        };
        context.LedgerTransaction.Add(transaction);
        await context.SaveChangesAsync();

        line.Credit = 100m;
        line.Debit = 0m;
        context.Entry(line).State = EntityState.Modified;
        var update = () => context.SaveChangesAsync();
        await update.Should().ThrowAsync<InvalidOperationException>().WithMessage("*append-only*");

        context.ChangeTracker.Clear();
        var stored = await context.LedgerLine.AsTracking().SingleAsync(l => l.LedgerLineId == line.LedgerLineId);
        context.LedgerLine.Remove(stored);
        var delete = () => context.SaveChangesAsync();
        await delete.Should().ThrowAsync<InvalidOperationException>().WithMessage("*append-only*");
    }

    private static LedgerService CreateService()
    {
        var unitOfWork = new Mock<IUnitOfWork>();
        var repository = new Mock<IGenericRepository<LedgerTransaction>>();
        repository
            .Setup(r => r.AnyAsync(It.IsAny<Expression<Func<LedgerTransaction, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        unitOfWork.Setup(u => u.Repository<LedgerTransaction>()).Returns(repository.Object);
        return new LedgerService(unitOfWork.Object, NullLogger<LedgerService>.Instance);
    }
}