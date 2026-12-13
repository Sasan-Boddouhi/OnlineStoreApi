using Application.Entities;
using BusinessLogic.DTOs.User;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace OnlineStore.Tests.Unit.Contract;

/// <summary>
/// Batch 73 — حذف کامل ماژول Employee (<c>Employee</c>، <c>EmployeeType</c>، <c>User.UserType</c> و <c>UserDto.UserType</c>).
/// </summary>
public class Phase15Batch73EmployeeRemovalTests
{
    [Fact]
    public void UserDto_HasNoUserTypeProperty()
    {
        typeof(UserDto).GetProperty("UserType").Should().BeNull();
    }

    [Fact]
    public void UserEntity_HasNoEmployeeOrUserTypeProperties()
    {
        typeof(User).GetProperty("UserType").Should().BeNull();
        typeof(User).GetProperty("Employee").Should().BeNull();
    }

    [Fact]
    public void DomainAssembly_DoesNotContainEmployeeTypes()
    {
        var typeNames = typeof(User).Assembly.GetTypes().Select(t => t.Name).ToList();
        typeNames.Should().NotContain(new[] { "Employee", "EmployeeType", "UserType" });
    }

    [Fact]
    public void DbContextModel_ExcludesEmployeeTablesAndUserTypeColumn()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;

        using var db = new AppDbContext(options, Enumerable.Empty<ISaveChangesInterceptor>());
        var entityNames = db.Model.GetEntityTypes().Select(e => e.ClrType.Name).ToList();
        entityNames.Should().NotContain(new[] { "Employee", "EmployeeType" });

        var userEntity = db.Model.FindEntityType(typeof(User));
        userEntity.Should().NotBeNull();
        userEntity!.FindProperty("UserType").Should().BeNull();
    }
}
