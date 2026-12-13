using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Fixtures;
using OnlineStore.Tests.Integration.Infrastructure;

namespace OnlineStore.Tests.Integration.Contract;

/// <summary>
/// Batch 73 — پس از حذف ماژول Employee و ستون/فیلد <c>UserType</c>،
/// هیچ کاربری از دست نمی‌رود و پاسخ‌های کاربر/احراز هویت دیگر <c>userType</c> ندارند.
/// </summary>
public class Phase15Batch73EmployeeRemovalTests : ControllerIntegrationTestBase
{
    public Phase15Batch73EmployeeRemovalTests(IntegrationTestFactory<Program> factory) : base(factory) { }

    [Fact]
    public async Task Login_UsersList_AndCreateUser_DoNotExposeUserType_AndUsersArePreserved()
    {
        var loginResp = await Client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            PhoneNumber = "09123456789",
            Password = "Test@123",
            DeviceId = $"b73-{Guid.NewGuid():N}"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var loginDoc = JsonDocument.Parse(await loginResp.Content.ReadAsStringAsync());
        var accessToken = loginDoc.RootElement.GetProperty("accessToken").GetString()!;
        var loginUser = loginDoc.RootElement.GetProperty("user");
        loginUser.TryGetProperty("userType", out _).Should().BeFalse("UserDto دیگر نباید فیلد userType داشته باشد");

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(accessToken);
        jwt.Claims.Should().NotContain(c => string.Equals(c.Type, "userType", StringComparison.OrdinalIgnoreCase));

        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        var meResp = await Client.GetAsync("/api/v1/auth/me");
        meResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var meDoc = JsonDocument.Parse(await meResp.Content.ReadAsStringAsync());
        meDoc.RootElement.TryGetProperty("userType", out _).Should().BeFalse();

        var usersResp = await Client.GetAsync("/api/v1/users");
        usersResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var usersDoc = JsonDocument.Parse(await usersResp.Content.ReadAsStringAsync());
        var items = usersDoc.RootElement.GetProperty("items").EnumerateArray().ToList();
        items.Should().Contain(u => u.GetProperty("phoneNumber").GetString() == "09123456789",
            "حذف ماژول Employee نباید کاربران موجود را حذف کند");
        foreach (var item in items)
            item.TryGetProperty("userType", out _).Should().BeFalse();

        var newPhone = $"0912{Random.Shared.Next(1000000, 9999999):D7}";
        var createResp = await Client.PostAsJsonAsync("/api/v1/users", new
        {
            FirstName = "Batch73",
            LastName = "User",
            PhoneNumber = newPhone,
            Password = "Password@123",
            Email = $"b73-{Guid.NewGuid():N}@example.com",
            DateOfBirth = "1370/01/01"
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.Created, await createResp.Content.ReadAsStringAsync());
        using var createdDoc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync());
        createdDoc.RootElement.TryGetProperty("userType", out _).Should().BeFalse();

        var createdUserId = createdDoc.RootElement.GetProperty("userId").GetInt32();
        var db = GetService<AppDbContext>();
        (await db.Customer.AsNoTracking().AnyAsync(c => c.UserId == createdUserId)).Should().BeTrue(
            "هر کاربر تازه‌ساخته‌شده بدون نیاز به UserType پروفایل Customer می‌گیرد");
    }
}
