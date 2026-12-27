using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Online_Store_Application.Middleware;
using Xunit;

namespace OnlineStore.Tests.Integration.Middleware;

public sealed class DatabaseErrorClassifierTests
{
    [Fact]
    public void IsForeignKeyViolation_SqliteExtendedCode787_ReturnsTrue()
    {
        var inner = new SqliteException("SQLite Error 19: 'FOREIGN KEY constraint failed'.", 19, 787);
        var ex = new DbUpdateException("FK error", inner);

        DatabaseErrorClassifier.IsForeignKeyViolation(ex).Should().BeTrue();
    }

    [Fact]
    public void IsForeignKeyViolation_SqliteCode19WithForeignKeyMessage_ReturnsTrue()
    {
        var inner = new SqliteException("FOREIGN KEY constraint failed", 19);
        var ex = new DbUpdateException("FK error", inner);

        DatabaseErrorClassifier.IsForeignKeyViolation(ex).Should().BeTrue();
    }

    [Fact]
    public void IsForeignKeyViolation_SqliteUniqueConstraint_ReturnsFalse()
    {
        var inner = new SqliteException("SQLite Error 19: 'UNIQUE constraint failed: User.Email'.", 19, 2067);
        var ex = new DbUpdateException("Unique error", inner);

        DatabaseErrorClassifier.IsForeignKeyViolation(ex).Should().BeFalse();
    }

    [Fact]
    public void IsForeignKeyViolation_UnrelatedException_ReturnsFalse()
    {
        var ex = new DbUpdateException("Unknown error", new InvalidOperationException("boom"));

        DatabaseErrorClassifier.IsForeignKeyViolation(ex).Should().BeFalse();
    }
}