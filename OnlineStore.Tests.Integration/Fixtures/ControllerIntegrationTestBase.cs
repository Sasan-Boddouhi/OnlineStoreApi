using Application.Entities;
using Application.Interfaces.Security;
using DataLayer.Context;
using Microsoft.EntityFrameworkCore;
using OnlineStore.Tests.Integration.Infrastructure;
using System.Net.Http.Json;

namespace OnlineStore.Tests.Integration.Fixtures;

public abstract class ControllerIntegrationTestBase : BaseIntegrationTest
{
    protected ControllerIntegrationTestBase(IntegrationTestFactory<Program> factory) : base(factory) { }

    protected async Task<string> GetAdminTokenAsync()
    {
        var loginData = new
        {
            PhoneNumber = "09123456789",
            Password = "Test@123",
            DeviceId = "test-device"
        };

        var response = await Client.PostAsJsonAsync("/api/v1/auth/login", loginData);
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<TokenResponse>(TestJson.Options);
        return result!.AccessToken;
    }

    protected async Task<string> RegisterAndGetTokenAsync()
    {
        var db = GetService<AppDbContext>();
        var hasher = GetService<IPasswordHasher>();
        var customerRole = await db.Role.FirstAsync(r => r.Code == "Customer");

        var phone = $"0912{Random.Shared.Next(1000000, 9999999):D7}";
        const string password = "User@1234";
        var user = new User
        {
            FirstName = "Test",
            LastName = "Customer",
            PhoneNumber = phone,
            PasswordHash = hasher.Hash(password),
            SecurityStamp = Guid.NewGuid().ToString(),
            IsActive = true
        };
        db.User.Add(user);
        await db.SaveChangesAsync();

        db.UserRole.Add(new UserRole { UserId = user.UserId, RoleId = customerRole.RoleId });
        db.Customer.Add(new Customer { UserId = user.UserId });
        await db.SaveChangesAsync();

        var response = await Client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            PhoneNumber = phone,
            Password = password,
            DeviceId = $"cust-dev-{Guid.NewGuid():N}"
        });
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<TokenResponse>(TestJson.Options);
        return result!.AccessToken;
    }

    private class TokenResponse
    {
        public string AccessToken { get; set; } = default!;
        public string RefreshToken { get; set; } = default!;
    }
}