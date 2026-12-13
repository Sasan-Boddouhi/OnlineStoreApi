using Application.Common.Constants;
using Application.Entities;
using Application.Interfaces;
using Application.Interfaces.Security;
using BusinessLogic.Services.Implementations;
using DataLayer.Context;
using DataLayer.Repositories.Implementations;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Time.Testing;

namespace OnlineStore.Tests.Unit.Services;

public class Batch87TokenAndPermissionCacheTests
{
    private static AppDbContext CreateInMemoryContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options, Array.Empty<ISaveChangesInterceptor>());
    }

    private sealed class InMemoryTestCache : ICacheService
    {
        private readonly Dictionary<string, (object Value, DateTime? ExpiresAt)> _store = new();
        private readonly TimeProvider _clock;

        public InMemoryTestCache(TimeProvider clock) => _clock = clock;

        public int SetCount { get; private set; }
        public int RemoveCount { get; private set; }

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) where T : class
        {
            if (_store.TryGetValue(key, out var entry))
            {
                if (entry.ExpiresAt is null || entry.ExpiresAt > _clock.GetUtcNow().UtcDateTime)
                    return Task.FromResult(entry.Value as T);
                _store.Remove(key);
            }
            return Task.FromResult<T?>(null);
        }

        public Task SetAsync<T>(string key, T value, TimeSpan? expiry = null, CancellationToken ct = default) where T : class
        {
            SetCount++;
            var exp = expiry.HasValue ? _clock.GetUtcNow().UtcDateTime.Add(expiry.Value) : (DateTime?)null;
            _store[key] = (value, exp);
            return Task.CompletedTask;
        }

        public Task RemoveAsync(string key, CancellationToken ct = default)
        {
            RemoveCount++;
            _store.Remove(key);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task TokenValidationService_CachesActiveSessionWithinWindow_AndRejectsImmediatelyAfterInvalidation()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero));
        var cache = new InMemoryTestCache(clock);
        await using var db = CreateInMemoryContext();

        var user = new User
        {
            UserId = 10,
            FirstName = "A",
            LastName = "B",
            PhoneNumber = "09120000010",
            PasswordHash = "hash",
            SecurityStamp = "stamp-1",
            IsActive = true
        };
        var sid = Guid.NewGuid();
        var session = new UserSession
        {
            Id = sid,
            UserId = 10,
            User = user,
            DeviceId = "dev-1",
            Status = UserSession.SessionStatus.Active,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            LastActivityUtc = clock.GetUtcNow().UtcDateTime,
            AbsoluteExpiryUtc = clock.GetUtcNow().UtcDateTime.AddDays(1),
            RowVersion = new byte[8]
        };
        db.User.Add(user);
        db.UserSession.Add(session);
        await db.SaveChangesAsync();

        await using var uow = new UnitOfWork(db);
        var service = new TokenValidationService(uow, cache, clock);

        // First call populates cache.
        (await service.IsSessionValidAsync(10, sid, "stamp-1")).Should().BeTrue();
        cache.SetCount.Should().Be(1);

        // Wrong security stamp is rejected even when cached.
        (await service.IsSessionValidAsync(10, sid, "wrong-stamp")).Should().BeFalse();

        // Out-of-band DB revoke inside cache window: cached positive entry is still served until expiry.
        session.Status = UserSession.SessionStatus.Revoked;
        await db.SaveChangesAsync();

        clock.Advance(TimeSpan.FromSeconds(20));
        (await service.IsSessionValidAsync(10, sid, "stamp-1")).Should().BeTrue();
        cache.SetCount.Should().Be(1);

        // Explicit invalidation causes immediate DB re-check -> rejected.
        await service.InvalidateSessionAsync(sid);
        (await service.IsSessionValidAsync(10, sid, "stamp-1")).Should().BeFalse();
    }

    [Fact]
    public async Task TokenValidationService_RequeriesDatabase_AfterCacheTtlExpires()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero));
        var cache = new InMemoryTestCache(clock);
        await using var db = CreateInMemoryContext();

        var user = new User
        {
            UserId = 20,
            FirstName = "A",
            LastName = "B",
            PhoneNumber = "09120000020",
            PasswordHash = "hash",
            SecurityStamp = "stamp-1",
            IsActive = true
        };
        var sid = Guid.NewGuid();
        var session = new UserSession
        {
            Id = sid,
            UserId = 20,
            User = user,
            DeviceId = "dev-2",
            Status = UserSession.SessionStatus.Active,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            LastActivityUtc = clock.GetUtcNow().UtcDateTime,
            AbsoluteExpiryUtc = clock.GetUtcNow().UtcDateTime.AddDays(1),
            RowVersion = new byte[8]
        };
        db.User.Add(user);
        db.UserSession.Add(session);
        await db.SaveChangesAsync();

        await using var uow = new UnitOfWork(db);
        var service = new TokenValidationService(uow, cache, clock);

        (await service.IsSessionValidAsync(20, sid, "stamp-1")).Should().BeTrue();

        user.SecurityStamp = "stamp-2";
        await db.SaveChangesAsync();

        // Advance past 45s TTL -> must re-query and reject old stamp.
        clock.Advance(TokenValidationService.CacheTtl + TimeSpan.FromSeconds(1));
        (await service.IsSessionValidAsync(20, sid, "stamp-1")).Should().BeFalse();
        (await service.IsSessionValidAsync(20, sid, "stamp-2")).Should().BeTrue();
    }

    [Fact]
    public async Task RolePermissionCacheService_CachesPerRole_AndInvalidatesOnInvalidateRoleAsync()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 13, 10, 0, 0, TimeSpan.Zero));
        var cache = new InMemoryTestCache(clock);
        await using var db = CreateInMemoryContext();

        var perm = new Permission { PermissionId = 1, Code = PermissionCodes.OrdersRead, DisplayName = "Read Orders" };
        var role = new Role { RoleId = 1, Code = "OrderReader", DisplayName = "Order Reader", IsActive = true };
        db.Permission.Add(perm);
        db.Role.Add(role);
        db.RolePermission.Add(new RolePermission { RoleId = 1, PermissionId = 1 });
        await db.SaveChangesAsync();

        await using var uow = new UnitOfWork(db);
        var service = new RolePermissionCacheService(uow, cache, clock);

        (await service.HasPermissionAsync(new[] { "OrderReader" }, PermissionCodes.OrdersRead)).Should().BeTrue();
        cache.SetCount.Should().Be(1);

        // Mutate DB directly without invalidating: cache hit serves previous permission.
        db.RolePermission.RemoveRange(db.RolePermission);
        await db.SaveChangesAsync();

        (await service.HasPermissionAsync(new[] { "OrderReader" }, PermissionCodes.OrdersRead)).Should().BeTrue();

        // Invalidate role -> DB re-queried -> permission denied.
        await service.InvalidateRoleAsync("OrderReader");
        (await service.HasPermissionAsync(new[] { "OrderReader" }, PermissionCodes.OrdersRead)).Should().BeFalse();
    }
}
