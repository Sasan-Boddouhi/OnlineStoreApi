using Application.Common.Constants;
using Application.Common.Helpers;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Interfaces.Security;
using Application.Options;
using AutoMapper;
using BusinessLogic.Services.Implementations;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using DataLayer.Extensions;
using DataLayer.Repositories.Implementations;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using OnlineStore.Tests.Shared.BackgroundProcessing;

namespace OnlineStore.Tests.Unit.Services;

/// <summary>
/// Batch 91 (FP 37) — پوشاندن شماره موبایل در لاگ (SEC-15)، مقدار صحیح برای کالای عددی در افزودن/ساخت موجودی (BE-09)،
/// محافظ تودرتویی تراکنش در UnitOfWork (F-48) و تنظیم SplitQuery برای SQL Server (BE-05).
/// </summary>
public class Batch91CorrectnessTests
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
    public async Task UserService_GetByPhoneNumber_MasksPhoneInLogs()
    {
        await using var db = CreateInMemoryContext();
        await using var uow = new UnitOfWork(db);
        var logger = new RecordingLogger<UserService>();

        var service = new UserService(
            uow,
            Mock.Of<IPasswordHasher>(),
            Mock.Of<ICurrentUserService>(),
            logger,
            Mock.Of<ICacheService>(),
            Mock.Of<IMapper>(),
            Mock.Of<IAuditService>());

        await service.GetByPhoneNumberAsync("09123456789");

        logger.Messages.Should().NotContain(m => m.Contains("09123456789"),
            "raw phone numbers must never appear in logs (SEC-15)");
        logger.Messages.Should().Contain(m => m.Contains("0912***6789"));
    }

    [Fact]
    public async Task InventoryService_AddStockAsync_FractionalQuantityForPieceProduct_ThrowsUnprocessableEntity()
    {
        await using var db = CreateInMemoryContext();
        var (listingId, warehouseId) = await SeedPieceListingAndWarehouseAsync(db);
        await using var uow = new UnitOfWork(db);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(c => c.HasPermissionAsync(PermissionCodes.AdminFull, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        currentUser.Setup(c => c.HasPermissionAsync(PermissionCodes.SellerManage, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        currentUser.Setup(c => c.TryGetCurrentUserId()).Returns(1);

        var service = new InventoryService(
            uow,
            Options.Create(new InventorySettings { EnforceStock = true }),
            currentUser.Object,
            Mock.Of<ILogger<InventoryService>>());

        var act = () => service.AddStockAsync(listingId, warehouseId, 1.5m);

        (await act.Should().ThrowAsync<UnprocessableEntityException>())
            .Which.Code.Should().Be(ErrorCodes.QuantityInvalidForUnit.Code);
    }

    [Fact]
    public async Task InventoryService_CreateInventoryAsync_FractionalQuantityForPieceProduct_ThrowsUnprocessableEntity()
    {
        await using var db = CreateInMemoryContext();
        var (listingId, warehouseId) = await SeedPieceListingAndWarehouseAsync(db);
        await using var uow = new UnitOfWork(db);

        var currentUser = new Mock<ICurrentUserService>();
        currentUser.Setup(c => c.HasPermissionAsync(PermissionCodes.AdminFull, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        currentUser.Setup(c => c.HasPermissionAsync(PermissionCodes.SellerManage, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        currentUser.Setup(c => c.TryGetCurrentUserId()).Returns(1);

        var service = new InventoryService(
            uow,
            Options.Create(new InventorySettings { EnforceStock = true }),
            currentUser.Object,
            Mock.Of<ILogger<InventoryService>>());

        var act = () => service.CreateInventoryAsync(listingId, warehouseId, 2.5m);

        (await act.Should().ThrowAsync<UnprocessableEntityException>())
            .Which.Code.Should().Be(ErrorCodes.QuantityInvalidForUnit.Code);
    }

    [Fact]
    public async Task UnitOfWork_NestedBeginTransactionAsync_ThrowsInvalidOperationException()
    {
        await using var db = CreateInMemoryContext();
        await using var uow = new UnitOfWork(db);

        await uow.BeginTransactionAsync();

        var act = () => uow.BeginTransactionAsync();

        await act.Should().ThrowAsync<InvalidOperationException>(
            "nested BeginTransactionAsync must fail loudly instead of silently joining and letting an inner commit close the outer transaction (F-48)");
    }

    [Fact]
    public void DataLayer_AddDataLayerServices_ConfiguresSqlServerSplitQuery()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Mock.Of<ICurrentUserService>());
        services.AddDataLayerServices(new DatabaseOptions
        {
            DefaultConnection = "Server=localhost;Database=Dummy;Trusted_Connection=True;"
        });

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<AppDbContext>>();
        var relationalExt = RelationalOptionsExtension.Extract(options);

        relationalExt.Should().NotBeNull();
        relationalExt.QuerySplittingBehavior.Should().Be(QuerySplittingBehavior.SplitQuery);
    }

    private static async Task<(int ListingId, int WarehouseId)> SeedPieceListingAndWarehouseAsync(AppDbContext db)
    {
        var seller = new Seller { SellerId = 1, UserId = 1, StoreName = "Store", Status = SellerStatus.Approved, IsActive = true };
        var product = new Product { ProductId = 1, Name = "Phone", SubcategoryId = 1, Unit = UnitOfMeasurement.Piece, IsActive = true };
        var variant = new ProductVariant { VariantId = 1, ProductId = 1, Product = product, Name = "Black", IsActive = true };
        var listing = new SellerProduct { ListingId = 1, SellerId = 1, Seller = seller, VariantId = 1, Variant = variant, Price = 100_000m, Status = SellerProductStatus.Active };
        var warehouse = new Warehouse { WarehouseId = 1, Name = "Main", SellerId = 1, AddressId = 1 };

        db.Seller.Add(seller);
        db.Product.Add(product);
        db.ProductVariant.Add(variant);
        db.SellerProduct.Add(listing);
        db.Warehouse.Add(warehouse);
        await db.SaveChangesAsync();

        return (listing.ListingId, warehouse.WarehouseId);
    }
}