using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Application.Common.Constants;
using Application.Entities;
using Application.Interfaces.Security;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.Role;
using BusinessLogic.Services.Interfaces;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Authorization;

/// <summary>
/// Batch 87 (FP 27) — کش کوتاه‌مدت اعتبارسنجی توکن (نشست + SecurityStamp در یک کوئری)
/// و کش مجوزهای نقش با ابطال فوری هنگام لغو نشست، تغییر SecurityStamp یا ویرایش نقش.
/// </summary>
public class Phase15Batch87TokenValidationCacheTests : ControllerIntegrationTestBase
{
    private const string Password = "Passw0rd1";

    public Phase15Batch87TokenValidationCacheTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task TokenValidation_RespectsCacheWindow_WhenDbMutatedOutOfBand_AndRequeriesAfterExpiry()
    {
        var auth = await RegisterAndLoginAsync();
        var sessionId = ReadSessionId(auth.AccessToken);

        // Warm the session validation cache.
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        (await Client.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Revoke directly in DB without calling AuthService (no explicit invalidation).
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var session = await db.UserSession.AsTracking().SingleAsync(s => s.Id == sessionId);
            session.Status = UserSession.SessionStatus.Revoked;
            await db.SaveChangesAsync();
        }

        // Still inside the 30–60s cache window: cached validation is served.
        Factory.Clock.Advance(TimeSpan.FromSeconds(10));
        (await Client.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(
            HttpStatusCode.OK,
            "token validation should be served from the short-TTL session cache inside the cache window");

        // Advance past the cache window (still well inside the 15-minute JWT lifetime): must re-query DB and reject.
        Factory.Clock.Advance(TimeSpan.FromSeconds(60));
        (await Client.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(
            HttpStatusCode.Unauthorized,
            "once the cache window expires, token validation must re-query the database and reject the revoked session");
    }

    [Fact]
    public async Task TokenValidation_RevokedSessionViaLogout_IsRejectedImmediately()
    {
        var auth = await RegisterAndLoginAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        // Warm the session validation cache.
        (await Client.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Explicit logout must immediately invalidate the session cache.
        var logout = await Client.PostAsync("/api/v1/auth/logout", content: null);
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Immediate retry (0s elapsed) must be rejected without waiting for TTL.
        (await Client.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(
            HttpStatusCode.Unauthorized,
            "an explicitly revoked session must be rejected immediately");
    }

    [Fact]
    public async Task TokenValidation_SecurityStampChange_InvalidatesCachedSessionImmediately()
    {
        var auth = await RegisterAndLoginAsync();
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        // Warm the session validation cache.
        (await Client.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Role assignment rotates SecurityStamp without revoking the UserSession row; cache must still be invalidated immediately.
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var fakeUser = (FakeCurrentUserService)scope.ServiceProvider.GetRequiredService<Application.Interfaces.ICurrentUserService>();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var adminId = await db.User.Where(u => u.UserRoles.Any(ur => ur.Role.Code == "Admin")).Select(u => u.UserId).FirstAsync();
            fakeUser.CurrentUserId = adminId;
            fakeUser.CurrentUserRole = "Admin";

            var customerRoleId = await db.Role.Where(r => r.Code == "Customer").Select(r => r.RoleId).SingleAsync();
            var userService = scope.ServiceProvider.GetRequiredService<IUserService>();
            await userService.AssignRolesAsync(auth.User.UserId, new List<int> { customerRoleId });
        }

        // Immediate retry (0s elapsed) must be rejected because SecurityStamp changed.
        (await Client.GetAsync("/api/v1/auth/me")).StatusCode.Should().Be(
            HttpStatusCode.Unauthorized,
            "changing SecurityStamp must immediately invalidate cached session entries for that user");
    }

    [Fact]
    public async Task RolePermissions_AreCachedPerRole_AndInvalidatedImmediatelyOnRoleEdit()
    {
        var (roleId, roleCode, token) = await CreateCustomRoleUserAsync("Batch87Viewer", PermissionCodes.AdminFull);
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Warm role permission cache via an endpoint guarded by AdminOnly (PermissionCodes.AdminFull).
        (await Client.GetAsync("/api/v1/orders/admin")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Remove permission directly in DB (out-of-band, bypassing RoleService): within cache window it still succeeds.
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.RolePermission.AsTracking().Where(rp => rp.RoleId == roleId).ToListAsync();
            db.RolePermission.RemoveRange(rows);
            await db.SaveChangesAsync();
        }

        (await Client.GetAsync("/api/v1/orders/admin")).StatusCode.Should().Be(
            HttpStatusCode.OK,
            "role permissions should be served from the per-role cache inside its TTL");

        // Edit the role via IRoleService (no permissions): cache must be invalidated immediately -> 403 Forbidden.
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var roleService = scope.ServiceProvider.GetRequiredService<IRoleService>();
            await roleService.UpdateAsync(roleId, new UpdateRoleDto
            {
                Code = roleCode,
                DisplayName = "Batch87 Viewer Updated",
                IsActive = true,
                PermissionIds = new List<int>()
            });
        }

        (await Client.GetAsync("/api/v1/orders/admin")).StatusCode.Should().Be(
            HttpStatusCode.Forbidden,
            "editing a role must immediately invalidate its cached permissions");
    }

    private static Guid ReadSessionId(string accessToken)
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        return Guid.Parse(jwt.Claims.First(c => c.Type == "SessionId").Value);
    }

    private async Task<AuthResultDto> RegisterAndLoginAsync()
    {
        var phone = $"0912{Random.Shared.Next(1000000, 9999999):D7}";
        var deviceId = $"b87-dev-{Guid.NewGuid():N}";

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            var customerRole = await db.Role.FirstAsync(r => r.Code == "Customer");

            var user = new User
            {
                FirstName = "Batch87",
                LastName = "User",
                PhoneNumber = phone,
                PasswordHash = hasher.Hash(Password),
                SecurityStamp = Guid.NewGuid().ToString(),
                IsActive = true
            };
            db.User.Add(user);
            await db.SaveChangesAsync();

            db.UserRole.Add(new UserRole { UserId = user.UserId, RoleId = customerRole.RoleId });
            await db.SaveChangesAsync();
        }

        var response = await Client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            PhoneNumber = phone,
            Password,
            DeviceId = deviceId
        });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = await response.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options);
        return auth!;
    }

    private async Task<(int RoleId, string RoleCode, string AccessToken)> CreateCustomRoleUserAsync(string rolePrefix, string permissionCode)
    {
        var roleCode = $"{rolePrefix}_{Guid.NewGuid():N}"[..24];
        var phone = $"0913{Random.Shared.Next(1000000, 9999999):D7}";
        int roleId;

        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();

            var role = new Role { Code = roleCode, DisplayName = roleCode, IsSystem = false, IsActive = true };
            db.Role.Add(role);
            await db.SaveChangesAsync();
            roleId = role.RoleId;

            var permissionId = await db.Permission
                .Where(p => p.Code == permissionCode)
                .Select(p => p.PermissionId)
                .SingleAsync();
            db.RolePermission.Add(new RolePermission { RoleId = roleId, PermissionId = permissionId });

            var user = new User
            {
                FirstName = "Batch87",
                LastName = "RoleUser",
                PhoneNumber = phone,
                PasswordHash = hasher.Hash(Password),
                SecurityStamp = Guid.NewGuid().ToString(),
                IsActive = true
            };
            db.User.Add(user);
            await db.SaveChangesAsync();

            db.UserRole.Add(new UserRole { UserId = user.UserId, RoleId = roleId });
            await db.SaveChangesAsync();
        }

        var login = await Client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            PhoneNumber = phone,
            Password,
            DeviceId = $"b87-role-{Guid.NewGuid():N}"
        });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = await login.Content.ReadFromJsonAsync<AuthResultDto>(TestJson.Options);
        return (roleId, roleCode, auth!.AccessToken);
    }
}
