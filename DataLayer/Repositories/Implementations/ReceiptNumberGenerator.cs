using System.Data;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Application.Entities;
using Application.Interfaces;
using DataLayer.Context;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace DataLayer.Repositories.Implementations;

/// <summary>
/// Batch 74 (N11): شمارهٔ ترتیبی رسید از SQL Server <c>OrderReceiptSequence</c>،
/// و در ارائه‌دهنده‌های غیر SQL Server (مانند SQLite تست‌های یکپارچه) با همتای ایمنِ اتصال.
/// </summary>
public sealed class ReceiptNumberGenerator : IReceiptNumberGenerator
{
    private sealed class SequenceState
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public long LastIssued { get; set; }
    }

    private static readonly ConditionalWeakTable<DbConnection, SequenceState> NonSqlServerStates = new();

    private readonly AppDbContext _context;

    public ReceiptNumberGenerator(AppDbContext context) => _context = context;

    public async Task<(long SequenceNumber, string ReceiptNumber)> NextAsync(CancellationToken cancellationToken = default)
    {
        var sequenceNumber = _context.Database.IsSqlServer()
            ? await NextSqlServerAsync(cancellationToken)
            : await NextFallbackAsync(cancellationToken);

        return (sequenceNumber, Invoice.FormatReceiptNumber(sequenceNumber));
    }

    private async Task<long> NextSqlServerAsync(CancellationToken cancellationToken)
    {
        var connection = _context.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
            await connection.OpenAsync(cancellationToken);

        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.Transaction = _context.Database.CurrentTransaction?.GetDbTransaction();
            cmd.CommandText = "SELECT NEXT VALUE FOR [dbo].[OrderReceiptSequence];";
            var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
            return Convert.ToInt64(scalar);
        }
        finally
        {
            if (shouldClose)
                await connection.CloseAsync();
        }
    }

    private async Task<long> NextFallbackAsync(CancellationToken cancellationToken)
    {
        var connection = _context.Database.GetDbConnection();
        var state = NonSqlServerStates.GetOrCreateValue(connection);

        await state.Gate.WaitAsync(cancellationToken);
        try
        {
            var shouldClose = connection.State != ConnectionState.Open;
            if (shouldClose)
                await connection.OpenAsync(cancellationToken);

            try
            {
                await using var cmd = connection.CreateCommand();
                cmd.Transaction = _context.Database.CurrentTransaction?.GetDbTransaction();
                cmd.CommandText =
                    "SELECT MAX(v) FROM (" +
                    "SELECT COALESCE(MAX([InvoiceId]), 0) AS v FROM [Invoice] " +
                    "UNION ALL " +
                    "SELECT COALESCE(MAX([ReceiptSequenceNumber]), 0) AS v FROM [Invoice]" +
                    ");";
                var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
                var dbMax = scalar is null or DBNull ? 0L : Convert.ToInt64(scalar);

                var next = Math.Max(dbMax, state.LastIssued) + 1L;
                state.LastIssued = next;
                return next;
            }
            finally
            {
                if (shouldClose)
                    await connection.CloseAsync();
            }
        }
        finally
        {
            state.Gate.Release();
        }
    }
}
