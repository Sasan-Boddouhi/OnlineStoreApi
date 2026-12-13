using Application.Entities;
using Application.Interfaces;
using DataLayer.Context;
using DataLayer.Repositories.Implementations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Moq;
using FluentAssertions;

namespace OnlineStore.Tests.Unit.DataLayer;

public class AuditInterceptorTests
{
    private readonly Mock<ICurrentUserService> _currentUserMock;
    private readonly AuditInterceptor _interceptor;
    private readonly AppDbContext _context;

    public AuditInterceptorTests()
    {
        _currentUserMock = new Mock<ICurrentUserService>();
        _currentUserMock.Setup(c => c.TryGetCurrentUserId()).Returns(42);

        _interceptor = new AuditInterceptor(_currentUserMock.Object);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        _context = new AppDbContext(options, new[] { _interceptor });
    }

    [Fact]
    public void SavingChanges_OnAddedEntity_SetsAuditFields()
    {
        var product = new Product { Name = "Test", SubcategoryId = 1 };
        _context.Product.Add(product);
        _context.SaveChanges();

        product.CreatedOn.Should().NotBe(default(DateTime));
        product.ModifiedOn.Should().NotBe(default(DateTime));
        product.CreatedById.Should().Be(42);
        product.ModifiedById.Should().Be(42);
    }

    [Fact]
    public void SavingChanges_OnModifiedEntity_UpdatesModificationFields()
    {
        var product = new Product { Name = "Original", SubcategoryId = 1 };
        _context.Product.Add(product);
        _context.SaveChanges();

        var previousModifiedOn = product.ModifiedOn;

        product.Name = "Updated";
        _context.SaveChanges();

        product.ModifiedOn.Should().BeAfter(previousModifiedOn);
        product.ModifiedById.Should().Be(42);
        product.CreatedById.Should().Be(42); // unchanged
    }

    [Fact]
    public void SavingChanges_OnModifiedEntity_PreservesCreatedOnAndCreatedByIdEvenIfOverwritten()
    {
        var product = new Product { Name = "Original", SubcategoryId = 1 };
        _context.Product.Add(product);
        _context.SaveChanges();

        var originalCreatedOn = product.CreatedOn;
        var originalCreatedById = product.CreatedById;

        // Simulate an external update attempting to reset CreatedOn
        product.CreatedOn = default;
        product.CreatedById = null;
        product.Name = "UpdatedAgain";
        _context.SaveChanges();

        var entry = _context.Entry(product);
        entry.Property(nameof(AuditableEntity.CreatedOn)).IsModified.Should().BeFalse();
        entry.Property(nameof(AuditableEntity.CreatedById)).IsModified.Should().BeFalse();
    }

    [Fact]
    public void SavingChanges_WithoutCurrentUser_DoesNotThrow()
    {
        var interceptor = new AuditInterceptor(new Mock<ICurrentUserService>().Object);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var context = new AppDbContext(options, new[] { interceptor });

        var product = new Product { Name = "NoUser", SubcategoryId = 1 };
        context.Product.Add(product);
        context.SaveChanges();

        product.CreatedById.Should().BeNull();
    }

    [Fact]
    public void SavingChanges_UsesInjectedTimeProvider_ForCreatedOnAndModifiedOn()
    {
        var t0 = new DateTimeOffset(2099, 7, 1, 8, 0, 0, TimeSpan.Zero);
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(t0);
        var interceptor = new AuditInterceptor(_currentUserMock.Object, clock);

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        using var context = new AppDbContext(options, new[] { interceptor });

        var product = new Product { Name = "Initial", SubcategoryId = 1 };
        context.Product.Add(product);
        context.SaveChanges();

        product.CreatedOn.Should().Be(t0.UtcDateTime);
        product.ModifiedOn.Should().Be(t0.UtcDateTime);

        clock.Advance(TimeSpan.FromHours(3));
        product.Name = "Changed";
        context.SaveChanges();

        product.CreatedOn.Should().Be(t0.UtcDateTime);
        product.ModifiedOn.Should().Be(t0.AddHours(3).UtcDateTime);
    }
}