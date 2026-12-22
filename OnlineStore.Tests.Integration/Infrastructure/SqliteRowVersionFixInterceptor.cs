using Application.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace OnlineStore.Tests.Integration.Infrastructure;

public sealed class SqliteRowVersionFixInterceptor : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        FixRowVersion(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        FixRowVersion(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private static void FixRowVersion(DbContext? context)
    {
        if (context is null) return;

        foreach (var entry in context.ChangeTracker.Entries()
                     .Where(e => e.State == EntityState.Added || e.State == EntityState.Modified))
        {
            if (entry.Entity is UserSession session &&
                (session.RowVersion is null || session.RowVersion.Length == 0))
                session.RowVersion = new byte[8];

            if (entry.Entity is RefreshTokenEntity token &&
                (token.RowVersion is null || token.RowVersion.Length == 0))
                token.RowVersion = new byte[8];

            if (entry.Entity is Inventory inventory &&
                (inventory.RowVersion is null || inventory.RowVersion.Length == 0))
                inventory.RowVersion = new byte[8];

            if (entry.Entity is Order order &&
                (order.RowVersion is null || order.RowVersion.Length == 0))
                order.RowVersion = new byte[8];

            if (entry.Entity is SellerProduct sellerProduct &&
                (sellerProduct.RowVersion is null || sellerProduct.RowVersion.Length == 0))
                sellerProduct.RowVersion = new byte[8];

            if (entry.Entity is Coupon coupon &&
                (coupon.RowVersion is null || coupon.RowVersion.Length == 0))
                coupon.RowVersion = new byte[8];

            if (entry.Entity is SellerDebt sellerDebt &&
                (sellerDebt.RowVersion is null || sellerDebt.RowVersion.Length == 0))
                sellerDebt.RowVersion = new byte[8];

            if (entry.Entity is ReturnRequest returnRequest &&
                (returnRequest.RowVersion is null || returnRequest.RowVersion.Length == 0))
                returnRequest.RowVersion = new byte[8];

            if (entry.Entity is ExchangeRate exchangeRate &&
                (exchangeRate.RowVersion is null || exchangeRate.RowVersion.Length == 0))
                exchangeRate.RowVersion = new byte[8];

            if (entry.Entity is ProxyOrderSettings proxySettings &&
                (proxySettings.RowVersion is null || proxySettings.RowVersion.Length == 0))
                proxySettings.RowVersion = new byte[8];

            if (entry.Entity is ProxyOrder proxyOrder &&
                (proxyOrder.RowVersion is null || proxyOrder.RowVersion.Length == 0))
                proxyOrder.RowVersion = new byte[8];
        }
    }
}