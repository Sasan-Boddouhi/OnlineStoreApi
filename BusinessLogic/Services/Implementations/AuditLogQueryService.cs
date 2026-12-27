using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Audit;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;

namespace BusinessLogic.Services.Implementations;

/// <summary>Batch 66 — خواندن فقط-خواندنیِ AuditLog؛ نوشتن همچنان از <see cref="IAuditService"/> است.</summary>
public sealed class AuditLogQueryService : IAuditLogQueryService
{
    private const int MaxPageSize = 100;

    private readonly IUnitOfWork _unitOfWork;

    public AuditLogQueryService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<PagedResult<AuditLogDto>> GetAsync(
        int? userId,
        string? action,
        string? entityName,
        string? entityId,
        DateTime? fromUtc,
        DateTime? toUtc,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        (pageNumber, pageSize) = (Math.Max(1, pageNumber), Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, MaxPageSize));

        var from = fromUtc?.ToUniversalTime();
        var to = toUtc?.ToUniversalTime();
        if (from.HasValue && to.HasValue && from.Value > to.Value)
            throw new UnprocessableEntityException("بازهٔ تاریخ نامعتبر است؛ ابتدا باید پیش از پایان باشد.", "VALIDATION_ERROR");

        var spec = new Spec<AuditLog>();

        if (userId.HasValue)
            spec.Where(a => a.UserId == userId.Value);
        if (!string.IsNullOrWhiteSpace(action))
        {
            var value = action.Trim();
            spec.Where(a => a.Action == value);
        }
        if (!string.IsNullOrWhiteSpace(entityName))
        {
            var value = entityName.Trim();
            spec.Where(a => a.EntityName == value);
        }
        if (!string.IsNullOrWhiteSpace(entityId))
        {
            var value = entityId.Trim();
            spec.Where(a => a.EntityId == value);
        }
        if (from.HasValue)
            spec.Where(a => a.OccurredOnUtc >= from.Value);
        if (to.HasValue)
            spec.Where(a => a.OccurredOnUtc <= to.Value);

        spec.OrderByDescending(a => a.OccurredOnUtc).ThenByDescending(a => a.AuditLogId);

        var repository = _unitOfWork.Repository<AuditLog>();
        var total = await repository.CountAsync(spec, cancellationToken);
        var items = await repository.ListAsync(
            spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

        return new PagedResult<AuditLogDto>
        {
            Items = items.Select(a => new AuditLogDto
            {
                AuditLogId = a.AuditLogId,
                OccurredOnUtc = a.OccurredOnUtc,
                UserId = a.UserId,
                Action = a.Action,
                EntityName = a.EntityName,
                EntityId = a.EntityId,
                IpAddress = a.IpAddress,
                Details = a.Details
            }).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }
}