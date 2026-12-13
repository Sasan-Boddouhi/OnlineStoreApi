using Application.Interfaces;
using DataLayer.Context;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Collections.Concurrent;
using System.Data;

namespace DataLayer.Repositories.Implementations;

/// <summary>
/// Batch 92 (FP 38) — پیاده‌سازی قفل ارسال Outbox:
/// روی SQL Server از <c>sp_getapplock</c> با <c>@LockOwner = 'Session'</c> و <c>@LockTimeout = 0</c> استفاده می‌کند
/// تا هم‌زمان فقط یک replica صف را پردازش کند؛ روی ارائه‌دهندگان غیر SQL Server (تست‌های SQLite) از قفل درون‌پردازشی بهره می‌برد.
/// </summary>
public sealed class SqlServerOutboxDispatchLock : IOutboxDispatchLock
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> InProcessLocks = new(StringComparer.Ordinal);

    private readonly AppDbContext _dbContext;

    public SqlServerOutboxDispatchLock(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<IAsyncDisposable?> TryAcquireAsync(string resourceName, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(resourceName))
            throw new ArgumentException("Resource name is required.", nameof(resourceName));

        if (_dbContext.Database.IsSqlServer())
        {
            var connectionString = _dbContext.Database.GetConnectionString();
            if (string.IsNullOrWhiteSpace(connectionString))
                return null;

            var connection = new SqlConnection(connectionString);
            try
            {
                await connection.OpenAsync(cancellationToken);
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = "EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0;";
                cmd.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resourceName });
                var resultParam = new SqlParameter("@result", SqlDbType.Int) { Direction = ParameterDirection.Output };
                cmd.Parameters.Add(resultParam);

                await cmd.ExecuteNonQueryAsync(cancellationToken);

                var code = resultParam.Value is int i ? i : -999;
                if (code < 0)
                {
                    await connection.DisposeAsync();
                    return null;
                }

                return new SqlAppLockLease(connection, resourceName);
            }
            catch
            {
                await connection.DisposeAsync();
                throw;
            }
        }

        var sem = InProcessLocks.GetOrAdd(resourceName, _ => new SemaphoreSlim(1, 1));
        if (!await sem.WaitAsync(0, cancellationToken))
            return null;

        return new SemaphoreLease(sem);
    }

    private sealed class SqlAppLockLease(SqlConnection connection, string resourceName) : IAsyncDisposable
    {
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            try
            {
                if (connection.State == ConnectionState.Open)
                {
                    await using var cmd = connection.CreateCommand();
                    cmd.CommandText = "EXEC sp_releaseapplock @Resource = @resource, @LockOwner = 'Session';";
                    cmd.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resourceName });
                    await cmd.ExecuteNonQueryAsync();
                }
            }
            catch
            {
                // Closing the session connection releases the Session-owned app lock automatically.
            }
            finally
            {
                await connection.DisposeAsync();
            }
        }
    }

    private sealed class SemaphoreLease(SemaphoreSlim semaphore) : IAsyncDisposable
    {
        private int _disposed;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                semaphore.Release();
            return ValueTask.CompletedTask;
        }
    }
}