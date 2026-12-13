using Application.Common.Constants;
using Application.Exceptions;
using FluentAssertions;

namespace OnlineStore.Tests.Integration.Infrastructure;

/// <summary>Batch 89 (FP 34) — FakeCurrentUserService به‌طور پیش‌فرض ناشناس است.</summary>
public class FakeCurrentUserServiceTests
{
    [Fact]
    public async Task DefaultsToAnonymous_UntilExplicitlyConfigured()
    {
        var fake = new FakeCurrentUserService();

        fake.IsAuthenticated().Should().BeFalse();
        fake.TryGetCurrentUserId().Should().BeNull();
        fake.GetCurrentUserName().Should().Be("Anonymous");
        fake.GetCurrentUserRole().Should().BeNull();
        fake.HasPermission(PermissionCodes.AdminFull).Should().BeFalse();
        (await fake.HasPermissionAsync(PermissionCodes.AdminFull)).Should().BeFalse();
        fake.Invoking(f => f.GetCurrentUserId()).Should().Throw<UnauthorizedException>();
    }
}
