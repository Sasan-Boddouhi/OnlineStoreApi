using System.Linq.Expressions;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using Application.Interfaces.Security;
using Application.Interfaces.Services;
using AutoMapper;
using BusinessLogic.DTOs.Address;
using BusinessLogic.DTOs.User;
using BusinessLogic.Services.Implementations;
using BusinessLogic.Services.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;

namespace OnlineStore.Tests.Unit.Services;

public class UserServiceCreateTests
{
    private readonly Mock<IUnitOfWork> _uowMock = new();
    private readonly Mock<IPasswordHasher> _hasherMock = new();
    private readonly Mock<ICurrentUserService> _currentUserMock = new();
    private readonly Mock<ILogger<UserService>> _loggerMock = new();
    private readonly Mock<ICacheService> _cacheMock = new();
    private readonly Mock<IMapper> _mapperMock = new();
    private readonly Mock<IAuditService> _auditMock = new();
    private readonly Mock<IGenericRepository<User>> _userRepoMock = new();
    private readonly Mock<IGenericRepository<Address>> _addressRepoMock = new();

    private readonly UserService _service;

    public UserServiceCreateTests()
    {
        _uowMock.Setup(u => u.Repository<User>()).Returns(_userRepoMock.Object);
        _uowMock.Setup(u => u.Repository<Address>()).Returns(_addressRepoMock.Object);
        _uowMock.Setup(u => u.BeginTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _uowMock.Setup(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _uowMock.Setup(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _uowMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(1);
        _cacheMock.Setup(c => c.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        _service = new UserService(
            _uowMock.Object,
            _hasherMock.Object,
            _currentUserMock.Object,
            _loggerMock.Object,
            _cacheMock.Object,
            _mapperMock.Object,
            _auditMock.Object);
    }

    private static CreateUserDto CreateDto(string phone = "09120000000", List<CreateAddressDto>? addresses = null)
        => new()
        {
            FirstName = "Ali",
            LastName = "Rezaei",
            PhoneNumber = phone,
            Password = "Test@123",
            Email = "ali@example.com",
            DateOfBirth = "1370/01/01",
            Addresses = addresses
        };

    private static User CreateUser(int id = 5)
        => new()
        {
            UserId = id,
            FirstName = "Ali",
            LastName = "Rezaei",
            PhoneNumber = "09120000000",
            PasswordHash = "hashed",
            SecurityStamp = Guid.NewGuid().ToString()
        };

    [Fact]
    public async Task CreateAsync_ValidDto_CreatesUserAndReturnsUserDto()
    {
        var dto = CreateDto();
        var user = CreateUser();

        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _mapperMock.Setup(m => m.Map<User>(dto)).Returns(user);
        _mapperMock.Setup(m => m.Map<UserDto>(user)).Returns(new UserDto { UserId = user.UserId, PhoneNumber = user.PhoneNumber });
        _hasherMock.Setup(h => h.Hash(dto.Password)).Returns("hashed");

        var result = await _service.CreateAsync(dto, CancellationToken.None);

        result.UserId.Should().Be(user.UserId);
        user.IsActive.Should().BeTrue();
        user.PasswordHash.Should().Be("hashed");
        user.DateOfBirth.Should().NotBeNull();
        _userRepoMock.Verify(r => r.AddAsync(user, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_DuplicatePhone_ThrowsConflictException()
    {
        var dto = CreateDto();
        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var act = () => _service.CreateAsync(dto, CancellationToken.None);
        var exception = await act.Should().ThrowAsync<ConflictException>();
        exception.Which.Code.Should().Be("USER_PHONE_EXISTS");
        _uowMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_ValidDto_HashesPassword()
    {
        var dto = CreateDto();
        var user = CreateUser();

        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _mapperMock.Setup(m => m.Map<User>(dto)).Returns(user);
        _mapperMock.Setup(m => m.Map<UserDto>(user)).Returns(new UserDto { UserId = user.UserId });
        _hasherMock.Setup(h => h.Hash(dto.Password)).Returns("secure-hash");

        await _service.CreateAsync(dto, CancellationToken.None);

        _hasherMock.Verify(h => h.Hash(dto.Password), Times.Once);
        user.PasswordHash.Should().Be("secure-hash");
    }

    [Fact]
    public async Task CreateAsync_WithAddresses_PersistsValidAddresses()
    {
        var addresses = new List<CreateAddressDto>
        {
            new() { CityId = 1, Plaque = "12", Unit = "1", PostalCode = "1234567890", RecipientFirstName = "Ali", RecipientLastName = "Rezaei", IsDefault = true },
            new() { CityId = 2, Plaque = " ", Unit = "2", PostalCode = "0987654321", RecipientFirstName = "Sara", RecipientLastName = "Rezaei", IsDefault = false }
        };
        var dto = CreateDto(addresses: addresses);
        var user = CreateUser(7);
        var mappedAddress = new Address
        {
            AddressId = 10,
            CityId = 1,
            Plaque = "12",
            Unit = "1",
            PostalCode = "1234567890",
            RecipientFirstName = "Ali",
            RecipientLastName = "Rezaei"
        };

        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _mapperMock.Setup(m => m.Map<User>(dto)).Returns(user);
        _mapperMock.Setup(m => m.Map<UserDto>(user)).Returns(new UserDto { UserId = user.UserId });
        _mapperMock.Setup(m => m.Map<Address>(addresses[0])).Returns(mappedAddress);
        _hasherMock.Setup(h => h.Hash(dto.Password)).Returns("hashed");

        await _service.CreateAsync(dto, CancellationToken.None);

        _addressRepoMock.Verify(
            r => r.AddRangeAsync(
                It.Is<IEnumerable<Address>>(items =>
                    items.Count() == 1 &&
                    items.Single().UserId == user.UserId &&
                    items.Single().Plaque == "12"),
                It.IsAny<CancellationToken>()),
            Times.Once);
        _mapperMock.Verify(m => m.Map<Address>(addresses[1]), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_SuccessfulCreation_CommitsTransaction()
    {
        var dto = CreateDto();
        var user = CreateUser();

        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _mapperMock.Setup(m => m.Map<User>(dto)).Returns(user);
        _mapperMock.Setup(m => m.Map<UserDto>(user)).Returns(new UserDto { UserId = user.UserId });
        _hasherMock.Setup(h => h.Hash(dto.Password)).Returns("hashed");

        await _service.CreateAsync(dto, CancellationToken.None);

        _uowMock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _uowMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_PersistenceFailure_RollsBackTransaction()
    {
        var dto = CreateDto();
        var user = CreateUser();

        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _mapperMock.Setup(m => m.Map<User>(dto)).Returns(user);
        _hasherMock.Setup(h => h.Hash(dto.Password)).Returns("hashed");
        _uowMock.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("persistence failed"));

        var act = () => _service.CreateAsync(dto, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        _uowMock.Verify(u => u.RollbackTransactionAsync(It.IsAny<CancellationToken>()), Times.Once);
        _uowMock.Verify(u => u.CommitTransactionAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_SuccessfulCreation_InvalidatesAllUsersCache()
    {
        var dto = CreateDto();
        var user = CreateUser();

        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _mapperMock.Setup(m => m.Map<User>(dto)).Returns(user);
        _mapperMock.Setup(m => m.Map<UserDto>(user)).Returns(new UserDto { UserId = user.UserId });
        _hasherMock.Setup(h => h.Hash(dto.Password)).Returns("hashed");

        await _service.CreateAsync(dto, CancellationToken.None);

        _cacheMock.Verify(c => c.RemoveAsync("AllUsersFull", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_SuccessfulCreation_ReturnsCreatedUserId()
    {
        var dto = CreateDto();
        var user = CreateUser(42);

        _userRepoMock.Setup(r => r.AnyAsync(It.IsAny<Expression<Func<User, bool>>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _mapperMock.Setup(m => m.Map<User>(dto)).Returns(user);
        _mapperMock.Setup(m => m.Map<UserDto>(user)).Returns(new UserDto { UserId = 42 });
        _hasherMock.Setup(h => h.Hash(dto.Password)).Returns("hashed");

        var result = await _service.CreateAsync(dto, CancellationToken.None);

        result.UserId.Should().Be(42);
    }
}
