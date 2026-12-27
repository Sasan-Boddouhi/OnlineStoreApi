using Application.Interfaces;
using Application.Options;
using DataLayer.Context;
using DataLayer.Repositories.Implementations;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DataLayer.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddDataLayerServices(
        this IServiceCollection services,
        DatabaseOptions databaseOptions)
    {
        services.AddScoped<AuditInterceptor>();
        services.AddDbContext<AppDbContext>((serviceProvider, options) =>
        {
            // Batch 91 (BE-05): جلوگیری از انفجار دکارتی در Includeهای چندگانه روی SQL Server.
            options.UseSqlServer(
                databaseOptions.DefaultConnection,
                sql => sql.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery));
            var auditInterceptor = serviceProvider.GetRequiredService<AuditInterceptor>();
            options.AddInterceptors(auditInterceptor);
        });

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped(typeof(IGenericRepository<>), typeof(GenericRepository<>));
        services.AddScoped<IReceiptNumberGenerator, ReceiptNumberGenerator>();
        services.AddScoped<IOutboxDispatchLock, SqlServerOutboxDispatchLock>();

        return services;
    }
}