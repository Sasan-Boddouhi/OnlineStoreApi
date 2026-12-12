using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Interfaces.Security;
using AutoMapper;
using BusinessLogic.DTOs.Auth;
using BusinessLogic.DTOs.User;
using BusinessLogic.Services.Implementations;
using BusinessLogic.Services.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using System.Linq.Expressions;
using System.Security.Claims;
using Xunit;

namespace OnlineStore.Tests.Unit.Services;

public class AuthServiceTests
{
    /// <summary>F-20: اطلاعات اتصالی که کنترلر از خود درخواست HTTP می‌خواند.</summary>
    private static readonly ClientRequestInfo Client = new("203.0.113.9", "unit-test-agent/1.0");

    private readonly Mock<IUnitOfWork> _uowMock;
    private readonly Mock<IJwtTokenService> _jwtMock;
    private readonly Mock<IPasswordHasher> _hasherMock;
    private readonly Mock<IMapper> _mapperMock;
    private readonly Mock<ILogger<AuthService>> _loggerMock;

    private readonly Mock<IGenericRepository<User>> _userRepoMock;
    private readonly Mock<IGenericRepository<UserSession>> _sessionRepoMock;
    private readonly Mock<IGenericRepository<RefreshTokenEntity>> _refreshTokenRepoMock;
    private readonly Mock<IGenericRepository<UserRole>> _userRoleRepoMock;

    private readonly AuthService _service;

    public AuthServiceTests()
    {
        _uowMock = new Mock<IUnitOfWork>();
        _jwtMock = new Mock<IJwtTokenService>();
        _hasherMock = new Mock<IPasswordHasher>();
        _mapperMock = new Mock<IMapper>();
        _loggerMock = new Mock<ILogger<AuthService>>();

        _userRepoMock = new Mock<IGenericRepository<User>>();
        _sessionRepoMock = new Mock<IGenericRepository<UserSession>>();
        _refreshTokenRepoMock = new Mock<IGenericRepository<RefreshTokenEntity>>();
        _userRoleRepoMock = new Mock<IGenericRepository<UserRole>>();

        _uowMock.Setup(u => u.Repository<User>()).Returns(_userRepoMock.Object);
        _uowMock.Setup(u => u.Repository<UserSession>()).Returns(_sessionRepoMock.Object);
        _uowMock.Setup(u => u.Repository<RefreshTokenEntity>()).Returns(_refreshTokenRepoMock.Object);
        _uowMock.Setup(u => u.Repository<UserRole>()).Returns(_userRoleRepoMock.Object);

        // تراکنش‌ها
        _uowMock.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _uowMock.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _uowMock.Setup(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        // پایه‌ای‌ترین Setup برای SaveChanges (در صورت نیاز با Callback قابل تغییر)
        _uowMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        // مهم: ListAsync برای RefreshTokenEntity به طور پیش‌فرض خالی برگردانده شود
        _refreshTokenRepoMock
            .Setup(r => r.ListAsync(It.IsAny<Spec<RefreshTokenEntity>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<RefreshTokenEntity>());

        // Phase 1: پیش‌فرض هیچ نقشی — کاربر با نقش پیش‌فرض Customer صادر می‌شود
        _userRoleRepoMock
            .Setup(r => r.ListAsync(It.IsAny<Spec<UserRole>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<UserRole>());

        _service = new AuthService(
            _uowMock.Object,
            _jwtMock.Object,
            _hasherMock.Object,
            _mapperMock.Object,
            _loggerMock.Object,
            TimeProvider.System,
            Microsoft.Extensions.Options.Options.Create(new Application.Options.UserSessionOptions()),
            // Batch 46 (N9): AuthService now needs IOtpService for the verified-phone check at registration.
            // These tests are about roles, conflicts and tokens, so the verification is accepted here;
            // the check itself is covered by OtpServiceTests and AuthOtpIntegrationTests.
            _otpMock.Object,
            // Batch 47 (SEC-03): the login throttle replaces the stored account lock.
            _throttleMock.Object);
    }

    private readonly Mock<IOtpService> _otpMock = new();
    private readonly Mock<ILoginThrottle> _throttleMock = new();

    // ---------------------------------------------------------------
    // REGISTER - SUCCESS
    // ---------------------------------------------------------------
    [Fact]
    public async Task RegisterAsync_ValidDto_ReturnsAuthResult()
    {
        var dto = new RegisterDto
        {
            FirstName = "Ali",
            LastName = "Rezaei",
            PhoneNumber = "09121111111",
            Password = "Strong@123",
            DateOfBirth = "1370/01/01",
            DeviceId = "dev1"
        };

        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(false);

        _hasherMock.Setup(h => h.Hash(dto.Password)).Returns("hashed");
        _hasherMock.Setup(h => h.Hash(It.IsAny<string>())).Returns("hashed_refresh");

        _jwtMock.Setup(j => j.GenerateToken(It.IsAny<List<Claim>>())).Returns("access");
        _jwtMock.Setup(j => j.GenerateRefreshToken()).Returns("refresh_raw");

        _mapperMock.Setup(m => m.Map<UserDto>(It.IsAny<User>())).Returns(new UserDto { PhoneNumber = dto.PhoneNumber });

        var result = await _service.RegisterAsync(dto, Client);

        result.Should().NotBeNull();
        result.AccessToken.Should().Be("access");
        result.RefreshToken.Should().Be("refresh_raw");
    }

    // ---------------------------------------------------------------
    // REGISTER - DUPLICATE PHONE
    // ---------------------------------------------------------------
    [Fact]
    public async Task RegisterAsync_DuplicatePhone_ThrowsConflictException()
    {
        var dto = new RegisterDto
        {
            PhoneNumber = "09120000000",
            FirstName = "Ali",
            LastName = "Ahmadi",
            Password = "123456"
        };

        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(true);

        Func<Task> act = () => _service.RegisterAsync(dto, Client);
        // Batch 11b: duplicate phone is a ConflictException (409); it was a BusinessException (400).
        await act.Should().ThrowAsync<ConflictException>()
                 .WithMessage("*شماره تماس تکراری*");

        _uowMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---------------------------------------------------------------
    // REGISTER - PHONE VERIFICATION (Batch 46)
    // ---------------------------------------------------------------
    [Fact]
    public async Task RegisterAsync_WithoutVerifiedPhone_ThrowsPhoneNotVerified_BeforeLookingUpTheAccount()
    {
        var dto = new RegisterDto { PhoneNumber = "+98 912 111 1111", FirstName = "A", LastName = "B", Password = "Strong@123" };
        _otpMock.Setup(o => o.ConsumeVerificationAsync("09121111111", OtpPurpose.Register, null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UnprocessableEntityException(ErrorCodes.PhoneNotVerified.Message, ErrorCodes.PhoneNotVerified.Code));

        var act = () => _service.RegisterAsync(dto, Client);

        (await act.Should().ThrowAsync<UnprocessableEntityException>()).Which.Code.Should().Be("PHONE_NOT_VERIFIED");
        _userRepoMock.Verify(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()), Times.Never,
            "no account lookup without a verified phone (no enumeration through register)");
        _userRepoMock.Verify(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
        _uowMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RegisterAsync_WithVerifiedPhone_CreatesAConfirmedUser()
    {
        var dto = new RegisterDto { PhoneNumber = "09121111112", FirstName = "A", LastName = "B", Password = "Strong@123", PhoneVerificationToken = "tok" };
        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _hasherMock.Setup(h => h.Hash(It.IsAny<string>())).Returns("hashed");
        _jwtMock.Setup(j => j.GenerateRefreshToken()).Returns("refresh_raw");
        _jwtMock.Setup(j => j.GenerateToken(It.IsAny<List<Claim>>())).Returns("access");
        _mapperMock.Setup(m => m.Map<UserDto>(It.IsAny<User>())).Returns(new UserDto());
        User? added = null;
        _userRepoMock.Setup(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Callback<User, CancellationToken>((u, _) => added = u).Returns(Task.CompletedTask);

        await _service.RegisterAsync(dto, Client);

        _otpMock.Verify(o => o.ConsumeVerificationAsync("09121111112", OtpPurpose.Register, "tok", It.IsAny<CancellationToken>()), Times.Once);
        added!.PhoneNumberConfirmed.Should().BeTrue();
    }

    // ---------------------------------------------------------------
    // RBAC - MULTI ROLE CLAIMS (Phase 1)
    // ---------------------------------------------------------------
    [Fact]
    public async Task RegisterAsync_UserHasMultipleRoles_EmitsOneRoleClaimPerRole_WithoutRoleRanking()
    {
        var dto = new RegisterDto
        {
            FirstName = "Ali",
            LastName = "Rezaei",
            PhoneNumber = "09121111111",
            Password = "Strong@123",
            DateOfBirth = "1370/01/01",
            DeviceId = "dev1"
        };

        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(false);
        _hasherMock.Setup(h => h.Hash(It.IsAny<string>())).Returns("hashed");
        _jwtMock.Setup(j => j.GenerateRefreshToken()).Returns("refresh_raw");
        _mapperMock.Setup(m => m.Map<UserDto>(It.IsAny<User>())).Returns(new UserDto());

        _userRoleRepoMock
            .Setup(r => r.ListAsync(It.IsAny<Spec<UserRole>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<UserRole>
            {
                new() { UserId = 1, Role = new Role { Code = "Seller", DisplayName = "Seller" } },
                new() { UserId = 1, Role = new Role { Code = "Manager", DisplayName = "Manager" } }
            });

        List<Claim>? captured = null;
        _jwtMock.Setup(j => j.GenerateToken(It.IsAny<List<Claim>>()))
                .Callback<List<Claim>>(claims => captured = claims)
                .Returns("access");

        await _service.RegisterAsync(dto, Client);

        captured.Should().NotBeNull();
        var roleClaims = captured!.Where(c => c.Type == ClaimTypes.Role).Select(c => c.Value).ToList();

        roleClaims.Should().BeEquivalentTo(new[] { "Manager", "Seller" });
        roleClaims[0].Should().Be("Manager",
            "Batch 57: نقش‌ها الفبایی‌اند؛ رتبه‌بندی قدیمی Admin/Manager/... حذف شد");
    }

    [Fact]
    public async Task RegisterAsync_UserHasNoRoles_FallsBackToCustomer()
    {
        var dto = new RegisterDto
        {
            FirstName = "Ali",
            LastName = "Rezaei",
            PhoneNumber = "09121111111",
            Password = "Strong@123",
            DateOfBirth = "1370/01/01",
            DeviceId = "dev1"
        };

        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(false);
        _hasherMock.Setup(h => h.Hash(It.IsAny<string>())).Returns("hashed");
        _jwtMock.Setup(j => j.GenerateRefreshToken()).Returns("refresh_raw");
        _mapperMock.Setup(m => m.Map<UserDto>(It.IsAny<User>())).Returns(new UserDto());

        List<Claim>? captured = null;
        _jwtMock.Setup(j => j.GenerateToken(It.IsAny<List<Claim>>()))
                .Callback<List<Claim>>(claims => captured = claims)
                .Returns("access");

        await _service.RegisterAsync(dto, Client);

        var roleClaims = captured!.Where(c => c.Type == ClaimTypes.Role).Select(c => c.Value).ToList();
        roleClaims.Should().ContainSingle().Which.Should().Be("Customer");
    }

    // ---------------------------------------------------------------
    // LOGIN - SUCCESS
    // ---------------------------------------------------------------
    [Fact]
    public async Task LoginAsync_ValidCredentials_ReturnsAuthResult()
    {
        var user = new User
        {
            UserId = 1,
            FirstName = "Test",
            LastName = "User",
            PhoneNumber = "09121111111",
            PasswordHash = "hashed",
            IsActive = true,
            UserType = UserType.Customer,
            SecurityStamp = "stamp"
        };

        var loginDto = new LoginDto { PhoneNumber = "09121111111", Password = "123456", DeviceId = "dev" };

        _userRepoMock.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<User>>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(user);

        _hasherMock.Setup(h => h.Verify(loginDto.Password, user.PasswordHash)).Returns(true);
        _hasherMock.Setup(h => h.Hash(It.IsAny<string>())).Returns("hashed_refresh");
        _jwtMock.Setup(j => j.GenerateToken(It.IsAny<List<Claim>>())).Returns("access");
        _jwtMock.Setup(j => j.GenerateRefreshToken()).Returns("refresh_raw");
        _mapperMock.Setup(m => m.Map<UserDto>(It.IsAny<User>())).Returns(new UserDto { PhoneNumber = user.PhoneNumber });

        // نشست‌های فعال (برای LimitActiveSessionsAsync) را خالی برگردان
        _sessionRepoMock.Setup(r => r.ListAsync(It.IsAny<Spec<UserSession>>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<UserSession>());

        UserSession? created = null;
        _sessionRepoMock.Setup(r => r.AddAsync(It.IsAny<UserSession>(), It.IsAny<CancellationToken>()))
                        .Callback<UserSession, CancellationToken>((s, _) => created = s)
                        .Returns(Task.CompletedTask);

        var result = await _service.LoginAsync(loginDto, Client);

        result.Should().NotBeNull();
        result!.AccessToken.Should().Be("access");
        result.RefreshToken.Should().Be("refresh_raw");

        // F-20: IP و User-Agent نشست از اتصال می‌آیند، نه از بدنهٔ درخواست.
        created.Should().NotBeNull();
        created!.IpAddress.Should().Be(Client.IpAddress);
        created.UserAgent.Should().Be(Client.UserAgent);
        created.DeviceId.Should().Be("dev");
    }

    // ---------------------------------------------------------------
    // LOGIN - SESSION LIMIT EXCEEDED
    // ---------------------------------------------------------------
    [Fact]
    public async Task LoginAsync_SessionLimitExceeded_RevokesOldestSessions()
    {
        var user = new User
        {
            UserId = 1,
            FirstName = "Test",
            LastName = "User",
            PhoneNumber = "09121111111",
            PasswordHash = "hashed",
            IsActive = true,
            UserType = UserType.Customer,
            SecurityStamp = "stamp"
        };
        var loginDto = new LoginDto { PhoneNumber = "09121111111", Password = "123456", DeviceId = "dev" };

        var activeSessions = Enumerable.Range(1, 6).Select(i => new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = 1,
            Status = UserSession.SessionStatus.Active,
            CreatedAtUtc = DateTime.UtcNow.AddHours(-i)
        }).ToList();

        _userRepoMock.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<User>>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(user);
        _hasherMock.Setup(h => h.Verify(loginDto.Password, user.PasswordHash)).Returns(true);
        _hasherMock.Setup(h => h.Hash(It.IsAny<string>())).Returns("hashed_refresh");
        _jwtMock.Setup(j => j.GenerateToken(It.IsAny<List<Claim>>())).Returns("access");
        _jwtMock.Setup(j => j.GenerateRefreshToken()).Returns("refresh_raw");
        _mapperMock.Setup(m => m.Map<UserDto>(It.IsAny<User>())).Returns(new UserDto { PhoneNumber = user.PhoneNumber });

        // برگرداندن نشست‌های فعال برای LimitActiveSessionsAsync
        _sessionRepoMock.Setup(r => r.ListAsync(It.IsAny<Spec<UserSession>>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(activeSessions);

        // ListAsync برای RefreshTokenEntity قبلاً به صورت خالی تنظیم شده، می‌توانیم همان را نگه داریم

        var result = await _service.LoginAsync(loginDto, Client);

        result.Should().NotBeNull();
        result!.AccessToken.Should().Be("access");

        // دو نشست قدیمی‌ترین باید Revoked شده باشند
        activeSessions[0].Status.Should().Be(UserSession.SessionStatus.Revoked);
        activeSessions[1].Status.Should().Be(UserSession.SessionStatus.Revoked);
        // بقیه باید Active بمانند
        activeSessions[2].Status.Should().Be(UserSession.SessionStatus.Active);
    }

    // ---------------------------------------------------------------
    // LOGIN - WRONG PASSWORD
    // ---------------------------------------------------------------
    [Fact]
    public async Task LoginAsync_WrongPassword_ReturnsNull()
    {
        var user = new User
        {
            UserId = 1,
            FirstName = "Test",
            LastName = "User",
            PhoneNumber = "09120000000",
            PasswordHash = "hashed",
            IsActive = true,
            UserType = UserType.Customer,
            SecurityStamp = "stamp"
        };
        var loginDto = new LoginDto { PhoneNumber = "09120000000", Password = "wrong" };

        _userRepoMock.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<User>>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(user);
        _hasherMock.Setup(h => h.Verify(loginDto.Password, user.PasswordHash)).Returns(false);

        var result = await _service.LoginAsync(loginDto, Client);
        result.Should().BeNull();

        user.FailedLoginAttempts.Should().Be(1);
        _uowMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // ---------------------------------------------------------------
    // LOGIN - THROTTLE (Batch 47, SEC-03: replaces the 15-minute account lock)
    // ---------------------------------------------------------------
    [Fact]
    public async Task Batch47_LoginAsync_WhileThePhoneAndIpAreThrottled_Answers429TooManyAttempts_BeforeCheckingThePassword()
    {
        var user = new User
        {
            UserId = 1,
            FirstName = "Test",
            LastName = "User",
            PhoneNumber = "09120000000",
            PasswordHash = "hashed",
            IsActive = true,
            UserType = UserType.Customer,
            SecurityStamp = "stamp"
        };
        _userRepoMock.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<User>>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(user);
        // a lock left over from before Batch 47 must not lock the account by itself
        user.LockoutEnd = DateTime.UtcNow.AddMinutes(10);
        _throttleMock.Setup(t => t.GetRetryAfter("09120000000", Client.IpAddress)).Returns(TimeSpan.FromSeconds(45));

        var act = () => _service.LoginAsync(new LoginDto { PhoneNumber = "09120000000", Password = "correct" }, Client);
        var ex = await act.Should().ThrowAsync<TooManyRequestsException>();

        ex.Which.StatusCode.Should().Be(429);
        ex.Which.Code.Should().Be("TOO_MANY_ATTEMPTS");
        ex.Which.RetryAfterSeconds.Should().Be(45);
        _hasherMock.Verify(h => h.Verify(It.IsAny<string>(), It.IsAny<string>()), Times.Never, "a throttled request costs no BCrypt work");
    }

    [Fact]
    public async Task Batch47_LoginAsync_WrongPassword_CountsOneFailureForTheCanonicalPhoneAndIp()
    {
        var user = new User
        {
            UserId = 1,
            FirstName = "Test",
            LastName = "User",
            PhoneNumber = "09120000000",
            PasswordHash = "hashed",
            IsActive = true,
            UserType = UserType.Customer,
            SecurityStamp = "stamp"
        };
        _userRepoMock.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<User>>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(user);
        _hasherMock.Setup(h => h.Verify(It.IsAny<string>(), user.PasswordHash)).Returns(false);

        // directive 2: the same phone in another format is the same throttle key (shared normaliser).
        var result = await _service.LoginAsync(new LoginDto { PhoneNumber = "+98 912 000 0000", Password = "wrong" }, Client);

        result.Should().BeNull();
        _throttleMock.Verify(t => t.RecordFailure("09120000000", Client.IpAddress), Times.Once);
        _throttleMock.Verify(t => t.RecordSuccess(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task Batch47_LoginAsync_UnknownPhone_CountsAFailureToo_AndCostsTheSameHashCheck()
    {
        _userRepoMock.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<User>>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync((User?)null);

        var result = await _service.LoginAsync(new LoginDto { PhoneNumber = "09120009999", Password = "wrong" }, Client);

        result.Should().BeNull();
        _throttleMock.Verify(t => t.RecordFailure("09120009999", Client.IpAddress), Times.Once, "an unknown phone is throttled exactly like a known one");
        _hasherMock.Verify(h => h.Verify("wrong", It.IsAny<string>()), Times.Once, "same BCrypt work as for a real account");
    }

    [Fact]
    public async Task LoginAsync_ALockLeftFromBeforeBatch47_IsClearedByASuccessfulLogin()
    {
        var user = new User
        {
            UserId = 1,
            FirstName = "Test",
            LastName = "User",
            PhoneNumber = "09120000000",
            PasswordHash = "hashed",
            IsActive = true,
            UserType = UserType.Customer,
            SecurityStamp = "stamp",
            FailedLoginAttempts = 5,
            LockoutEnd = DateTime.UtcNow.AddMinutes(10) // written by the old rule
        };
        _userRepoMock.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<User>>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync(user);
        _hasherMock.Setup(h => h.Verify("correct_pass", user.PasswordHash)).Returns(true);
        _jwtMock.Setup(j => j.GenerateToken(It.IsAny<List<Claim>>())).Returns("access_token");
        _jwtMock.Setup(j => j.GenerateRefreshToken()).Returns("refresh_token");
        _sessionRepoMock.Setup(r => r.ListAsync(It.IsAny<Spec<UserSession>>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync(new List<UserSession>());

        var result = await _service.LoginAsync(new LoginDto { PhoneNumber = "09120000000", Password = "correct_pass" }, Client);

        result.Should().NotBeNull("the correct password is no longer refused by a stored lock");
        user.LockoutEnd.Should().BeNull();
        user.FailedLoginAttempts.Should().Be(0);
        _throttleMock.Verify(t => t.RecordSuccess("09120000000", Client.IpAddress), Times.Once);
    }

    // ---------------------------------------------------------------
    // LOGIN - USER NOT FOUND
    // ---------------------------------------------------------------
    [Fact]
    public async Task LoginAsync_UserNotFound_ReturnsNull()
    {
        _userRepoMock.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<User>>(), It.IsAny<CancellationToken>()))
                     .ReturnsAsync((User?)null);

        var result = await _service.LoginAsync(new LoginDto(), Client);
        result.Should().BeNull();
    }

    // ---------------------------------------------------------------
    // REFRESH - VALID TOKEN
    // ---------------------------------------------------------------
    [Fact]
    public async Task RefreshTokenAsync_ValidRefreshToken_ReturnsNewAuthResult()
    {
        var rawToken = "valid_raw_refresh";
        var identifier = ComputeSha256(rawToken);
        var user = new User
        {
            UserId = 1,
            FirstName = "Test",
            LastName = "User",
            PhoneNumber = "09121111111",
            PasswordHash = "hashed",
            IsActive = true,
            UserType = UserType.Customer,
            SecurityStamp = "stamp"
        };
        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = 1,
            Status = UserSession.SessionStatus.Active,
            CreatedAtUtc = DateTime.UtcNow,
            LastActivityUtc = DateTime.UtcNow,
            AbsoluteExpiryUtc = DateTime.UtcNow.AddDays(30)
        };
        var refreshEntity = new RefreshTokenEntity
        {
            TokenIdentifier = identifier,
            IsRevoked = false,
            Session = session,
            SessionId = session.Id,
            User = user,
            UserId = user.UserId,
            ExpiryDate = DateTime.UtcNow.AddDays(7)  // باید آینده باشد
        };

        var mockRefreshRepo = new Mock<IGenericRepository<RefreshTokenEntity>>();
        // ListAsync برگرداندن خالی (برای احتیاط)
        mockRefreshRepo.Setup(r => r.ListAsync(It.IsAny<Spec<RefreshTokenEntity>>(), It.IsAny<CancellationToken>()))
                       .ReturnsAsync(new List<RefreshTokenEntity>());

        _uowMock.Setup(u => u.Repository<RefreshTokenEntity>()).Returns(mockRefreshRepo.Object);

        mockRefreshRepo.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<RefreshTokenEntity>>(), It.IsAny<CancellationToken>()))
                       .ReturnsAsync(refreshEntity);

        _hasherMock.Setup(h => h.Hash(It.IsAny<string>())).Returns("new_hashed_refresh");
        _jwtMock.Setup(j => j.GenerateToken(It.IsAny<List<Claim>>())).Returns("new_access");
        _jwtMock.Setup(j => j.GenerateRefreshToken()).Returns("new_raw_refresh");
        _mapperMock.Setup(m => m.Map<UserDto>(It.IsAny<User>())).Returns(new UserDto { PhoneNumber = user.PhoneNumber });

        // شبیه‌سازی تولید Id برای RefreshTokenEntity جدید
        int nextId = 1;
        mockRefreshRepo.Setup(r => r.AddAsync(It.IsAny<RefreshTokenEntity>(), It.IsAny<CancellationToken>()))
                       .Callback<RefreshTokenEntity, CancellationToken>((e, _) => e.Id = nextId++);

        var result = await _service.RefreshTokenAsync(rawToken);

        result.Should().NotBeNull();
        result!.AccessToken.Should().Be("new_access");
        result.RefreshToken.Should().Be("new_raw_refresh");
        refreshEntity.IsRevoked.Should().BeTrue();
    }

    /// <summary>
    /// Batch 71 (SEC-14): شناسهٔ ذخیره‌شدهٔ خراب (Base64 نامعتبر) نباید استثنا بدهد؛
    /// عدم تطابق ثابت‌زمان حساب می‌شود و مثل امضای نامعتبر، نشست باطل می‌شود.
    /// </summary>
    [Fact]
    public async Task RefreshTokenAsync_CorruptStoredIdentifier_IsRejectedWithoutThrowing()
    {
        var rawToken = "valid_raw_refresh";
        var user = new User
        {
            UserId = 1,
            FirstName = "Test",
            LastName = "User",
            PhoneNumber = "09121111111",
            PasswordHash = "hashed",
            IsActive = true,
            UserType = UserType.Customer,
            SecurityStamp = "stamp"
        };
        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = 1,
            Status = UserSession.SessionStatus.Active,
            CreatedAtUtc = DateTime.UtcNow,
            LastActivityUtc = DateTime.UtcNow,
            AbsoluteExpiryUtc = DateTime.UtcNow.AddDays(30)
        };
        var refreshEntity = new RefreshTokenEntity
        {
            Id = 7,
            TokenIdentifier = "not-a-base64-identifier!",
            IsRevoked = false,
            Session = session,
            SessionId = session.Id,
            User = user,
            UserId = user.UserId,
            ExpiryDate = DateTime.UtcNow.AddDays(7)
        };

        var mockRefreshRepo = new Mock<IGenericRepository<RefreshTokenEntity>>();
        mockRefreshRepo.Setup(r => r.ListAsync(It.IsAny<Spec<RefreshTokenEntity>>(), It.IsAny<CancellationToken>()))
                       .ReturnsAsync(new List<RefreshTokenEntity>());
        mockRefreshRepo.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<RefreshTokenEntity>>(), It.IsAny<CancellationToken>()))
                       .ReturnsAsync(refreshEntity);
        _uowMock.Setup(u => u.Repository<RefreshTokenEntity>()).Returns(mockRefreshRepo.Object);
        _uowMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);

        var result = await _service.RefreshTokenAsync(rawToken);

        result.Should().BeNull();
        session.Status.Should().Be(UserSession.SessionStatus.Revoked);
    }

    // ---------------------------------------------------------------
    // REFRESH - INVALID TOKEN
    // ---------------------------------------------------------------
    [Fact]
    public async Task RefreshTokenAsync_InvalidToken_ReturnsNull()
    {
        var mockRefreshRepo = new Mock<IGenericRepository<RefreshTokenEntity>>();
        mockRefreshRepo.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<RefreshTokenEntity>>(), It.IsAny<CancellationToken>()))
                       .ReturnsAsync((RefreshTokenEntity?)null);
        _uowMock.Setup(u => u.Repository<RefreshTokenEntity>()).Returns(mockRefreshRepo.Object);

        var result = await _service.RefreshTokenAsync("invalid");
        result.Should().BeNull();
    }

    // ---------------------------------------------------------------
    // REFRESH - REUSE DETECTION
    // ---------------------------------------------------------------
    [Fact]
    public async Task RefreshTokenAsync_ReusedRevokedToken_RevokesAllUserSessions()
    {
        var rawToken = "stolen_refresh";
        var identifier = ComputeSha256(rawToken);
        var user = new User
        {
            UserId = 1,
            FirstName = "Test",
            LastName = "User",
            PhoneNumber = "09121111111",
            PasswordHash = "hashed",
            IsActive = true,
            UserType = UserType.Customer,
            SecurityStamp = "stamp"
        };
        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = 1,
            Status = UserSession.SessionStatus.Active,
            CreatedAtUtc = DateTime.UtcNow,
            LastActivityUtc = DateTime.UtcNow,
            AbsoluteExpiryUtc = DateTime.UtcNow.AddDays(30)
        };
        var refreshEntity = new RefreshTokenEntity
        {
            TokenIdentifier = identifier,
            IsRevoked = true,
            ReplacedByTokenId = null,
            Session = session,
            SessionId = session.Id,
            User = user,
            UserId = user.UserId,
            ExpiryDate = DateTime.UtcNow.AddDays(7)  // آینده
        };

        var mockRefreshRepo = new Mock<IGenericRepository<RefreshTokenEntity>>();
        mockRefreshRepo.Setup(r => r.ListAsync(It.IsAny<Spec<RefreshTokenEntity>>(), It.IsAny<CancellationToken>()))
                       .ReturnsAsync(new List<RefreshTokenEntity>());
        _uowMock.Setup(u => u.Repository<RefreshTokenEntity>()).Returns(mockRefreshRepo.Object);

        mockRefreshRepo.Setup(r => r.FirstOrDefaultAsync(It.IsAny<Spec<RefreshTokenEntity>>(), It.IsAny<CancellationToken>()))
                       .ReturnsAsync(refreshEntity);

        var result = await _service.RefreshTokenAsync(rawToken);
        result.Should().BeNull();
        session.Status.Should().Be(UserSession.SessionStatus.Revoked);
    }

    // ---------------------------------------------------------------
    // LOGOUT SESSION
    // ---------------------------------------------------------------
    [Fact]
    public async Task LogoutSessionAsync_ExistingSession_RevokesSession()
    {
        var sessionId = Guid.NewGuid();
        var session = new UserSession { Id = sessionId, Status = UserSession.SessionStatus.Active };

        _sessionRepoMock.Setup(r => r.GetByIdAsync(sessionId, It.IsAny<CancellationToken>()))
                        .ReturnsAsync(session);

        await _service.LogoutSessionAsync(sessionId);

        session.Status.Should().Be(UserSession.SessionStatus.Revoked);
        session.RevokedAtUtc.Should().NotBeNull();
        _uowMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task LogoutSessionAsync_NonExistentSession_DoesNothing()
    {
        _sessionRepoMock.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
                        .ReturnsAsync((UserSession?)null);

        await _service.LogoutSessionAsync(Guid.NewGuid());
        _uowMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    // ---------------------------------------------------------------
    // LOGOUT ALL
    // ---------------------------------------------------------------
    [Fact]
    public async Task LogoutAllAsync_RevokesAllActiveSessions()
    {
        var userId = 1;
        var sessions = new List<UserSession>
    {
        new() { Id = Guid.NewGuid(), UserId = userId, Status = UserSession.SessionStatus.Active },
        new() { Id = Guid.NewGuid(), UserId = userId, Status = UserSession.SessionStatus.Active }
    };

        _sessionRepoMock.Setup(r => r.ListAsync(
                It.IsAny<Spec<UserSession>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(sessions);

        await _service.LogoutAllAsync(userId);

        sessions.Should().AllSatisfy(s =>
        {
            s.Status.Should().Be(UserSession.SessionStatus.Revoked);
            s.RevokedAtUtc.Should().NotBeNull();
        });

        _uowMock.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.AtLeastOnce);

        _uowMock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _uowMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    private static string ComputeSha256(string raw)
    {
        using var sha = System.Security.Cryptography.SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(raw)));
    }
}