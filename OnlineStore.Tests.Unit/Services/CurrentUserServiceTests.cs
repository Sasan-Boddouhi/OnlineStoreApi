using Application.Exceptions;
using Application.Interfaces;
using Application.Interfaces.Security;
using DataLayer.Context;
using DataLayer.Repositories.Implementations;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Online_Store_Application.Services;
using System.Security.Claims;

namespace OnlineStore.Tests.Unit.Services;

public class CurrentUserServiceTests
{
    private Mock<IHttpContextAccessor> _httpContextAccessorMock;
    private CurrentUserService _service;

    public CurrentUserServiceTests()
    {
        _httpContextAccessorMock = new Mock<IHttpContextAccessor>();
        _service = new CurrentUserService(_httpContextAccessorMock.Object);
    }

    private void SetupHttpContext(string? userIdClaim = null, string? roleClaim = null, bool isAuthenticated = true)
    {
        var user = new ClaimsPrincipal();
        if (isAuthenticated)
        {
            var claims = new List<Claim>();
            if (userIdClaim != null)
                claims.Add(new Claim(ClaimTypes.NameIdentifier, userIdClaim));
            if (roleClaim != null)
                claims.Add(new Claim(ClaimTypes.Role, roleClaim));
            user = new ClaimsPrincipal(new ClaimsIdentity(claims, "TestAuth"));
        }

        var context = new DefaultHttpContext { User = user };
        _httpContextAccessorMock.Setup(h => h.HttpContext).Returns(context);
    }

    [Fact]
    public void GetCurrentUserId_Authenticated_ReturnsId()
    {
        SetupHttpContext(userIdClaim: "123", isAuthenticated: true);
        _service.GetCurrentUserId().Should().Be(123);
    }

    [Fact]
    public void GetCurrentUserId_NotAuthenticated_Throws()
    {
        SetupHttpContext(userIdClaim: null, isAuthenticated: false);
        _service.Invoking(s => s.GetCurrentUserId())
            .Should().Throw<UnauthorizedException>()
            .WithMessage("*احراز هویت*");
    }

    [Fact]
    public void TryGetCurrentUserId_ReturnsNull_WhenNotAuthenticated()
    {
        SetupHttpContext(userIdClaim: null, isAuthenticated: false);
        _service.TryGetCurrentUserId().Should().BeNull();
    }

    [Fact]
    public void GetCurrentUserRole_ReturnsRole()
    {
        SetupHttpContext(roleClaim: "Admin");
        _service.GetCurrentUserRole().Should().Be("Admin");
    }

    [Fact]
    public void GetCurrentUserName_ReturnsName()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "TestUser") }, "TestAuth"));
        _httpContextAccessorMock.Setup(h => h.HttpContext).Returns(new DefaultHttpContext { User = user });
        _service.GetCurrentUserName().Should().Be("TestUser");
    }

    [Fact]
    public void AppDbContext_WithAuditInterceptor_And_CurrentUserService_ResolvesWithoutCircularDependency()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHttpContextAccessor>(_httpContextAccessorMock.Object);
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<AuditInterceptor>();
        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            options.UseInMemoryDatabase(Guid.NewGuid().ToString("N"));
            options.AddInterceptors(sp.GetRequiredService<AuditInterceptor>());
        });

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
        using var scope = provider.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var currentUser = scope.ServiceProvider.GetRequiredService<ICurrentUserService>();

        db.Should().NotBeNull();
        currentUser.Should().BeOfType<CurrentUserService>();
    }

    [Fact]
    public async Task HasPermissionAsync_ResolvesRolePermissionCache_LazilyFromServiceProvider()
    {
        SetupHttpContext(userIdClaim: "7", roleClaim: "Admin", isAuthenticated: true);

        var cacheMock = new Mock<IRolePermissionCacheService>();
        cacheMock
            .Setup(c => c.HasPermissionAsync(
                It.Is<IReadOnlyCollection<string>>(r => r.Contains("Admin")),
                "admin.full",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var services = new ServiceCollection();
        services.AddSingleton<IHttpContextAccessor>(_httpContextAccessorMock.Object);
        services.AddScoped(_ => cacheMock.Object);
        services.AddScoped<ICurrentUserService, CurrentUserService>();

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ICurrentUserService>();

        var allowed = await svc.HasPermissionAsync("admin.full");

        allowed.Should().BeTrue();
        cacheMock.VerifyAll();
    }
}