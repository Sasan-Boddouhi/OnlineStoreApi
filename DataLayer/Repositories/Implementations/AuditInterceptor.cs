using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Application.Interfaces;
using Application.Entities;

namespace DataLayer.Repositories.Implementations
{
    public class AuditInterceptor : SaveChangesInterceptor
    {
        private readonly ICurrentUserService _currentUserService;
        private readonly TimeProvider _timeProvider;

        public AuditInterceptor(ICurrentUserService currentUserService, TimeProvider? timeProvider = null)
        {
            _currentUserService = currentUserService;
            _timeProvider = timeProvider ?? TimeProvider.System;
        }

        public override InterceptionResult<int> SavingChanges(
            DbContextEventData eventData,
            InterceptionResult<int> result)
        {
            ApplyAudit(eventData.Context);
            return base.SavingChanges(eventData, result);
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            ApplyAudit(eventData.Context);
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        private void ApplyAudit(DbContext? context)
        {
            if (context == null) return;

            var entries = context.ChangeTracker.Entries()
                .Where(e => e.Entity is AuditableEntity &&
                           (e.State == EntityState.Added || e.State == EntityState.Modified));

            var userId = _currentUserService?.TryGetCurrentUserId();
            var now = _timeProvider.GetUtcNow().UtcDateTime;

            foreach (var entry in entries)
            {
                var entity = (AuditableEntity)entry.Entity;

                if (entry.State == EntityState.Added)
                {
                    entity.CreatedOn = now;
                    entity.ModifiedOn = now;
                    entity.CreatedById = userId;
                    entity.ModifiedById = userId;
                }
                else if (entry.State == EntityState.Modified)
                {
                    entity.ModifiedOn = now;
                    entity.ModifiedById = userId;
                    entry.Property(nameof(AuditableEntity.CreatedOn)).IsModified = false;
                    entry.Property(nameof(AuditableEntity.CreatedById)).IsModified = false;
                }
            }
        }
    }
}
