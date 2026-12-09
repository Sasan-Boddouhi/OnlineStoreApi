using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Application.Entities;
using Application.Interfaces.Security;
using DataLayer.Context;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OnlineStore.Tests.Integration.Infrastructure;
using Xunit;

namespace OnlineStore.Tests.Integration.Controllers;

/// <summary>Batch 47: میزبان تست با آدرس طرف اتصال قابل تعیین (هدر X-Test-Peer-Ip) تا کندسازی هر (IP، شماره) سنجیده شود.</summary>
public sealed class AuthPasswordTestFactory : IntegrationTestFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, PeerIpStartupFilter>());
    }
}

/// <summary>
/// Batch 47 (F-12 part 2, SEC-03, F-41) — بازیابی و تغییر رمز، مدیریت نشست‌ها و جایگزینی قفل ۱۵ دقیقه‌ای با کندسازی:
/// بازیابی با کد معتبر رمز را عوض می‌کند و همهٔ توکن‌های قبلی را باطل می‌کند؛ پاسخ «فراموشی» برای هر شماره یکسان است
/// (حساب سیستمی، غیرفعال یا ناموجود پیامک نمی‌گیرد)؛ حساب سیستمی هرگز رمزش بازیابی نمی‌شود؛ تغییر رمز با رمز فعلی نادرست 400؛
/// فهرست نشست‌ها فقط نشست‌های خود کاربر؛ ابطال نشست دیگری 404؛ پنج رمز نادرست از IP «الف» ورود درست از IP «ب» را نمی‌بندد.
/// </summary>
public class AuthPasswordIntegrationTests : IClassFixture<AuthPasswordTestFactory>, IAsyncLifetime
{
    private const string ForgotUrl = "/api/v1/auth/password/forgot";
    private const string ResetUrl = "/api/v1/auth/password/reset";
    private const string ChangeUrl = "/api/v1/auth/password/change";
    private const string SessionsUrl = "/api/v1/auth/sessions";
    private const string LogoutAllUrl = "/api/v1/auth/logout-all";
    private const string LoginUrl = "/api/v1/auth/login";
    private const string RefreshUrl = "/api/v1/auth/refresh";
    private const string MeUrl = "/api/v1/auth/me";

    private const string OldPassword = "OldPassw0rd";
    private const string NewPassword = "NewPassw0rd";

    private readonly AuthPasswordTestFactory _factory;
    private readonly HttpClient _client;

    public AuthPasswordIntegrationTests(AuthPasswordTestFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public Task InitializeAsync() => _factory.InitializeDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    // ---------------- forgot + reset ----------------

    [Fact]
    public async Task Reset_WithAValidCode_ChangesThePassword_AndEveryOldTokenStopsWorking()
    {
        const string phone = "09124700001";
        await CreateUserAsync(phone, OldPassword);
        var first = await LoginOkAsync(phone, OldPassword);
        var second = await LoginOkAsync(phone, OldPassword, device: "second");

        // directive 2: the phone of every new input goes through the shared normaliser.
        var forgot = await _client.PostAsJsonAsync(ForgotUrl, new { phoneNumber = "+98 912 470 0001" });
        forgot.StatusCode.Should().Be(HttpStatusCode.OK);
        var code = _factory.Sms.LastCodeFor(phone);

        var reset = await _client.PostAsJsonAsync(ResetUrl, new { phoneNumber = "۰۹۱۲۴۷۰۰۰۰۱", code, newPassword = NewPassword });
        reset.StatusCode.Should().Be(HttpStatusCode.NoContent, await reset.Content.ReadAsStringAsync());

        (await GetAsync(MeUrl, first.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await GetAsync(MeUrl, second.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _client.PostAsJsonAsync(RefreshUrl, new { refreshToken = first.RefreshToken })).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);

        (await LoginAsync(phone, OldPassword)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await LoginAsync(phone, NewPassword)).StatusCode.Should().Be(HttpStatusCode.OK);

        // the code is single-use.
        await AssertProblemAsync(
            await _client.PostAsJsonAsync(ResetUrl, new { phoneNumber = phone, code, newPassword = "Another1pass" }),
            HttpStatusCode.UnprocessableEntity, "OTP_INVALID");
    }

    [Fact]
    public async Task Forgot_AnswersTheSame_ForKnownUnknownInactiveAndSystemPhones_ButOnlyTheActiveOwnerGetsAnSms()
    {
        const string known = "09124700011";
        const string unknown = "09124700012";
        const string inactive = "09124700013";
        const string system = "09124700014";
        await CreateUserAsync(known, OldPassword);
        await CreateUserAsync(inactive, OldPassword, isActive: false);
        await CreateUserAsync(system, OldPassword, isActive: false, isSystem: true);

        var answers = new List<(HttpStatusCode Status, string Body)>();
        foreach (var phone in new[] { known, unknown, inactive, system })
        {
            var response = await _client.PostAsJsonAsync(ForgotUrl, new { phoneNumber = phone });
            answers.Add((response.StatusCode, await response.Content.ReadAsStringAsync()));
        }

        answers.Should().OnlyContain(a => a.Status == HttpStatusCode.OK);
        answers.Select(a => a.Body).Distinct().Should().ContainSingle("the answer never tells whether an account exists");

        _factory.Sms.MessagesTo(known).Should().ContainSingle();
        _factory.Sms.MessagesTo(unknown).Should().BeEmpty();
        _factory.Sms.MessagesTo(inactive).Should().BeEmpty();
        _factory.Sms.MessagesTo(system).Should().BeEmpty("a system account never receives a code (owner answer for 49b)");
    }

    /// <summary>پاسخ مالک به Batch 49b: هیچ مسیر بازیابی رمز برای حساب سیستمی کار نمی‌کند، حتی با کدی که پیش از سیستمی شدن صادر شده بود.</summary>
    [Fact]
    public async Task Reset_ForASystemAccount_FailsWithOtpInvalid_EvenWithACodeIssuedBeforeItBecameSystem()
    {
        const string phone = "09124700021";
        var userId = await CreateUserAsync(phone, OldPassword);
        (await _client.PostAsJsonAsync(ForgotUrl, new { phoneNumber = phone })).StatusCode.Should().Be(HttpStatusCode.OK);
        var code = _factory.Sms.LastCodeFor(phone);
        var hashBefore = await PasswordHashAsync(userId);

        await using (var scope = _factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.User.SingleAsync(u => u.UserId == userId);
            user.IsSystem = true;
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        await AssertProblemAsync(
            await _client.PostAsJsonAsync(ResetUrl, new { phoneNumber = phone, code, newPassword = NewPassword }),
            HttpStatusCode.UnprocessableEntity, "OTP_INVALID");

        (await PasswordHashAsync(userId)).Should().Be(hashBefore);
    }

    [Fact]
    public async Task Reset_WithAWrongCode_IsOtpInvalid_AndAWeakNewPassword_IsAValidationError()
    {
        const string phone = "09124700031";
        var userId = await CreateUserAsync(phone, OldPassword);
        await _client.PostAsJsonAsync(ForgotUrl, new { phoneNumber = phone });
        var code = _factory.Sms.LastCodeFor(phone);
        var wrong = code == "999999" ? "000000" : "999999";

        await AssertProblemAsync(
            await _client.PostAsJsonAsync(ResetUrl, new { phoneNumber = phone, code = wrong, newPassword = NewPassword }),
            HttpStatusCode.UnprocessableEntity, "OTP_INVALID");
        await AssertProblemAsync(
            await _client.PostAsJsonAsync(ResetUrl, new { phoneNumber = phone, code, newPassword = "onlyletters" }),
            HttpStatusCode.UnprocessableEntity, "VALIDATION_ERROR");

        (await LoginAsync(phone, OldPassword)).StatusCode.Should().Be(HttpStatusCode.OK, "nothing changed");
        (await PasswordHashAsync(userId)).Should().NotBeNullOrEmpty();
    }

    // ---------------- change ----------------

    [Fact]
    public async Task Change_WithAWrongCurrentPassword_Is400_AndTheSessionStays()
    {
        const string phone = "09124700041";
        await CreateUserAsync(phone, OldPassword);
        var tokens = await LoginOkAsync(phone, OldPassword);

        await AssertProblemAsync(
            await SendAsync(HttpMethod.Post, ChangeUrl, tokens.AccessToken, new { currentPassword = "Wrong1pass", newPassword = NewPassword }),
            HttpStatusCode.BadRequest, "CURRENT_PASSWORD_INVALID");

        (await GetAsync(MeUrl, tokens.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Change_WithTheRightCurrentPassword_SetsTheNewOne_AndEndsEverySession()
    {
        const string phone = "09124700042";
        await CreateUserAsync(phone, OldPassword);
        var tokens = await LoginOkAsync(phone, OldPassword);
        var other = await LoginOkAsync(phone, OldPassword, device: "other");

        var change = await SendAsync(HttpMethod.Post, ChangeUrl, tokens.AccessToken, new { currentPassword = OldPassword, newPassword = NewPassword });
        change.StatusCode.Should().Be(HttpStatusCode.NoContent, await change.Content.ReadAsStringAsync());

        (await GetAsync(MeUrl, tokens.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await GetAsync(MeUrl, other.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await LoginAsync(phone, OldPassword)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await LoginAsync(phone, NewPassword)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Change_ToAWeakPassword_IsAValidationError()
    {
        const string phone = "09124700043";
        await CreateUserAsync(phone, OldPassword);
        var tokens = await LoginOkAsync(phone, OldPassword);

        await AssertProblemAsync(
            await SendAsync(HttpMethod.Post, ChangeUrl, tokens.AccessToken, new { currentPassword = OldPassword, newPassword = "1234567" }),
            HttpStatusCode.UnprocessableEntity, "VALIDATION_ERROR");
    }

    // ---------------- sessions ----------------

    [Fact]
    public async Task Sessions_ListOnlyTheCallersActiveSessions_WithTheCurrentOneFlagged()
    {
        await CreateUserAsync("09124700051", OldPassword);
        await CreateUserAsync("09124700052", OldPassword);
        var mine = await LoginOkAsync("09124700051", OldPassword, device: "phone");
        await LoginOkAsync("09124700051", OldPassword, device: "laptop");
        await LoginOkAsync("09124700052", OldPassword, device: "someone-else");

        var response = await GetAsync(SessionsUrl, mine.AccessToken);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var sessions = (await response.Content.ReadFromJsonAsync<JsonElement>(TestJson.Options)).EnumerateArray().ToList();

        sessions.Should().HaveCount(2);
        sessions.Select(s => s.GetProperty("deviceName").GetString()).Should().BeEquivalentTo("phone", "laptop");
        sessions.Count(s => s.GetProperty("isCurrent").GetBoolean()).Should().Be(1);
        sessions.Single(s => s.GetProperty("isCurrent").GetBoolean()).GetProperty("deviceName").GetString().Should().Be("phone");
    }

    [Fact]
    public async Task RevokeSession_OfAnotherUser_Is404_AndOwnOtherSession_Is204AndEndsIt()
    {
        await CreateUserAsync("09124700061", OldPassword);
        await CreateUserAsync("09124700062", OldPassword);
        var mine = await LoginOkAsync("09124700061", OldPassword, device: "phone");
        var myLaptop = await LoginOkAsync("09124700061", OldPassword, device: "laptop");
        var theirs = await LoginOkAsync("09124700062", OldPassword, device: "theirs");

        var theirSessionId = await SessionIdAsync("theirs");
        await AssertProblemAsync(
            await SendAsync(HttpMethod.Delete, $"{SessionsUrl}/{theirSessionId}", mine.AccessToken),
            HttpStatusCode.NotFound, "SESSION_NOT_FOUND");
        (await GetAsync(MeUrl, theirs.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK, "another user's session is untouched");

        await AssertProblemAsync(
            await SendAsync(HttpMethod.Delete, $"{SessionsUrl}/{Guid.NewGuid()}", mine.AccessToken),
            HttpStatusCode.NotFound, "SESSION_NOT_FOUND");

        var laptopSessionId = await SessionIdAsync("laptop");
        (await SendAsync(HttpMethod.Delete, $"{SessionsUrl}/{laptopSessionId}", mine.AccessToken)).StatusCode
            .Should().Be(HttpStatusCode.NoContent);
        (await GetAsync(MeUrl, myLaptop.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await GetAsync(MeUrl, mine.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task LogoutAll_EndsEverySessionOfTheCaller_Only()
    {
        await CreateUserAsync("09124700071", OldPassword);
        await CreateUserAsync("09124700072", OldPassword);
        var a = await LoginOkAsync("09124700071", OldPassword, device: "a");
        var b = await LoginOkAsync("09124700071", OldPassword, device: "b");
        var other = await LoginOkAsync("09124700072", OldPassword, device: "other");

        (await SendAsync(HttpMethod.Post, LogoutAllUrl, a.AccessToken)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await GetAsync(MeUrl, a.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await GetAsync(MeUrl, b.AccessToken)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await _client.PostAsJsonAsync(RefreshUrl, new { refreshToken = b.RefreshToken })).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);
        (await GetAsync(MeUrl, other.AccessToken)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---------------- lockout redesign (SEC-03) ----------------

    [Fact]
    public async Task FiveWrongPasswordsFromIpA_DoNotBlockACorrectLoginFromIpB_AndIpAIsThrottledWithRetryAfter()
    {
        const string phone = "09124700081";
        await CreateUserAsync(phone, OldPassword);

        for (var i = 0; i < 5; i++)
        {
            var wrong = await LoginAsync(phone, "Wrong1pass", ip: "203.0.113.81");
            wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized, $"attempt {i + 1}: a generic 401, never ACCOUNT_LOCKED");
        }

        (await LoginAsync(phone, OldPassword, ip: "203.0.113.82")).StatusCode
            .Should().Be(HttpStatusCode.OK, "five failures from IP A must not lock the owner out on IP B");

        var throttled = await LoginAsync(phone, OldPassword, ip: "203.0.113.81");
        await AssertProblemAsync(throttled, HttpStatusCode.TooManyRequests, "TOO_MANY_ATTEMPTS");
        throttled.Headers.RetryAfter!.Delta!.Value.TotalSeconds.Should().BeGreaterThan(0);

        _factory.Clock.Advance(throttled.Headers.RetryAfter.Delta.Value + TimeSpan.FromSeconds(1));
        (await LoginAsync(phone, OldPassword, ip: "203.0.113.81")).StatusCode
            .Should().Be(HttpStatusCode.OK, "the delay is temporary");
    }

    [Fact]
    public async Task UnknownPhone_IsThrottledExactlyLikeAKnownOne_SoTheAnswerRevealsNoAccount()
    {
        const string knownPhone = "09124700091";
        const string unknownPhone = "09124700092";
        await CreateUserAsync(knownPhone, OldPassword);

        async Task<List<(HttpStatusCode, string?)>> SixWrongAsync(string phone, string ip)
        {
            var answers = new List<(HttpStatusCode, string?)>();
            for (var i = 0; i < 6; i++)
            {
                var response = await LoginAsync(phone, "Wrong1pass", ip);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                answers.Add((response.StatusCode,
                    json.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null));
            }
            return answers;
        }

        var known = await SixWrongAsync(knownPhone, "203.0.113.91");
        var unknown = await SixWrongAsync(unknownPhone, "203.0.113.92");

        unknown.Should().Equal(known);
        known.Last().Should().Be((HttpStatusCode.TooManyRequests, "TOO_MANY_ATTEMPTS"));
    }

    // ---------------- password policy ----------------

    [Theory]
    [InlineData("abcdefgh")]   // no digit
    [InlineData("12345678")]   // no letter
    [InlineData("abc1234")]    // 7 characters
    public async Task Register_WithAPasswordThatBreaksThePolicy_IsAValidationError(string password)
    {
        var response = await _client.PostRegisterWithVerifiedPhoneAsync(_factory, new
        {
            phoneNumber = "09124700101",
            password,
            firstName = "کاربر",
            lastName = "رمز",
            deviceId = "policy"
        });

        await AssertProblemAsync(response, HttpStatusCode.UnprocessableEntity, "VALIDATION_ERROR");
    }

    // ---------------- helpers ----------------

    private sealed record Tokens(string AccessToken, string RefreshToken);

    private async Task<int> CreateUserAsync(string phone, string password, bool isActive = true, bool isSystem = false)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
        var user = new User
        {
            FirstName = "Batch",
            LastName = "47",
            PhoneNumber = phone,
            PasswordHash = hasher.Hash(password),
            UserType = UserType.Customer,
            IsActive = isActive,
            IsSystem = isSystem,
            PhoneNumberConfirmed = true
        };
        db.User.Add(user);
        await db.SaveChangesAsync();
        return user.UserId;
    }

    private async Task<string> PasswordHashAsync(int userId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.User.AsNoTracking().SingleAsync(u => u.UserId == userId)).PasswordHash;
    }

    private async Task<Guid> SessionIdAsync(string deviceName)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.Set<UserSession>().AsNoTracking().SingleAsync(s => s.DeviceName == deviceName)).Id;
    }

    private Task<HttpResponseMessage> LoginAsync(string phone, string password, string ip = "203.0.113.200", string device = "batch47")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, LoginUrl)
        {
            Content = JsonContent.Create(new { phoneNumber = phone, password, deviceId = device, deviceName = device })
        };
        request.Headers.Add(RateLimitingTestFactory.PeerIpHeader, ip);
        return _client.SendAsync(request);
    }

    private async Task<Tokens> LoginOkAsync(string phone, string password, string device = "batch47")
    {
        var response = await LoginAsync(phone, password, device: device);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(TestJson.Options);
        return new Tokens(json.GetProperty("accessToken").GetString()!, json.GetProperty("refreshToken").GetString()!);
    }

    private Task<HttpResponseMessage> GetAsync(string url, string bearer) => SendAsync(HttpMethod.Get, url, bearer);

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string bearer, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (body is not null)
            request.Content = JsonContent.Create(body, options: TestJson.Options);
        return _client.SendAsync(request);
    }

    private static async Task AssertProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(status, body);
        using var json = JsonDocument.Parse(body);
        json.RootElement.GetProperty("code").GetString().Should().Be(code, body);
    }
}
