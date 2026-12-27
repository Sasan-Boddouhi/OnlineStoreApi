using Application.Entities;
using DataLayer.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace OnlineStore.Tests.Integration.Infrastructure;

public class TestAppDbContext : AppDbContext
{
    public TestAppDbContext(
        DbContextOptions<AppDbContext> options,
        IEnumerable<ISaveChangesInterceptor> interceptors)
        : base(options, interceptors)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // غیرفعال‌سازی تولید خودکار RowVersion برای SQLite
        modelBuilder.Entity<UserSession>()
            .Property(s => s.RowVersion)
            .ValueGeneratedNever();

        modelBuilder.Entity<RefreshTokenEntity>()
            .Property(r => r.RowVersion)
            .ValueGeneratedNever();

        // Phase 0: Inventory هم RowVersion دارد و SQLite آن را تولید نمی‌کند.
        modelBuilder.Entity<Inventory>()
            .Property(i => i.RowVersion)
            .ValueGeneratedNever();

        // M7.5: Order و SellerProduct هم RowVersion دارند و SQLite آن را تولید نمی‌کند.
        modelBuilder.Entity<Order>()
            .Property(o => o.RowVersion)
            .ValueGeneratedNever();

        modelBuilder.Entity<SellerProduct>()
            .Property(sp => sp.RowVersion)
            .ValueGeneratedNever();

        modelBuilder.Entity<Payment>()
            .Property(p => p.RowVersion)
            .ValueGeneratedNever();

        modelBuilder.Entity<OrderSellerGroup>()
            .Property(g => g.RowVersion)
            .ValueGeneratedNever();

        modelBuilder.Entity<SellerPayout>()
            .Property(p => p.RowVersion)
            .ValueGeneratedNever();

        // M7.13: Coupon and SellerDebt RowVersion for SQLite
        modelBuilder.Entity<Coupon>()
            .Property(c => c.RowVersion)
            .ValueGeneratedNever();

        modelBuilder.Entity<SellerDebt>()
            .Property(d => d.RowVersion)
            .ValueGeneratedNever();

        // Phase 16 (Batch 94): StoreSettings RowVersion for SQLite
        modelBuilder.Entity<StoreSettings>()
            .Property(s => s.RowVersion)
            .ValueGeneratedNever();

        // Phase 17 (Batch 105): Wallet RowVersion for SQLite
        modelBuilder.Entity<Wallet>()
            .Property(w => w.RowVersion)
            .ValueGeneratedNever();

        // Phase 17 (Batch 114): ReturnRequest RowVersion for SQLite
        modelBuilder.Entity<ReturnRequest>()
            .Property(r => r.RowVersion)
            .ValueGeneratedNever();

        // Phase 18 (Batch 118): ExchangeRate, ProxyOrderSettings, ProxyOrder RowVersion for SQLite
        modelBuilder.Entity<ExchangeRate>()
            .Property(e => e.RowVersion)
            .ValueGeneratedNever();

        modelBuilder.Entity<ProxyOrderSettings>()
            .Property(s => s.RowVersion)
            .ValueGeneratedNever();

        modelBuilder.Entity<ProxyOrder>()
            .Property(p => p.RowVersion)
            .ValueGeneratedNever();
    }
}