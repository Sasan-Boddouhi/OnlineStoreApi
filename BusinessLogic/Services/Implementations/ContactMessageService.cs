using Application.Common.Helpers;
using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using BusinessLogic.DTOs.Contact;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Implementations;

/// <summary>Phase 17 (Batch 108): پیاده‌سازی سرویس فرم تماس با ما.</summary>
public sealed class ContactMessageService : IContactMessageService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;
    private readonly TimeProvider _timeProvider;

    public ContactMessageService(
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser,
        TimeProvider? timeProvider = null)
    {
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ContactMessageDto> SubmitAsync(CreateContactMessageDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (string.IsNullOrWhiteSpace(dto.FullName) || string.IsNullOrWhiteSpace(dto.Subject) || string.IsNullOrWhiteSpace(dto.Message))
            throw new UnprocessableEntityException("نام، موضوع و متن پیام الزامی هستند.", "VALIDATION_ERROR");

        string? normalizedPhone = null;
        if (!string.IsNullOrWhiteSpace(dto.PhoneNumber))
            normalizedPhone = IranianPhoneNumber.NormalizeOrThrow(dto.PhoneNumber);

        var entity = new ContactMessage
        {
            FullName = dto.FullName.Trim().Length > 120 ? dto.FullName.Trim()[..120] : dto.FullName.Trim(),
            PhoneNumber = normalizedPhone,
            Email = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim(),
            Subject = dto.Subject.Trim().Length > 200 ? dto.Subject.Trim()[..200] : dto.Subject.Trim(),
            Message = dto.Message.Trim().Length > 3000 ? dto.Message.Trim()[..3000] : dto.Message.Trim(),
            Status = ContactMessageStatus.New,
            CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
        };

        await _unitOfWork.Repository<ContactMessage>().AddAsync(entity, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return MapDto(entity);
    }

    public async Task<PagedResult<ContactMessageDto>> GetAllAsync(
        ContactMessageStatus? status,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        pageNumber = Math.Max(1, pageNumber);
        pageSize = Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100);

        var query = _unitOfWork.Repository<ContactMessage>()
            .Query()
            .AsNoTracking()
            .AsQueryable();

        if (status.HasValue)
            query = query.Where(m => m.Status == status.Value);

        var total = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(m => m.CreatedAtUtc)
            .ThenByDescending(m => m.ContactMessageId)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<ContactMessageDto>
        {
            Items = items.Select(MapDto).ToList(),
            PageNumber = pageNumber,
            PageSize = pageSize,
            TotalCount = total
        };
    }

    public async Task<ContactMessageDto?> UpdateStatusAsync(
        int id,
        UpdateContactMessageDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (!Enum.IsDefined(dto.Status))
            throw new UnprocessableEntityException("وضعیت پیام نامعتبر است.", "VALIDATION_ERROR");

        var entity = await _unitOfWork.Repository<ContactMessage>()
            .FirstOrDefaultAsync(new Spec<ContactMessage>().Where(m => m.ContactMessageId == id).AsTracking(), cancellationToken);

        if (entity is null)
            return null;

        entity.Status = dto.Status;
        entity.AdminNote = string.IsNullOrWhiteSpace(dto.AdminNote) ? null : dto.AdminNote.Trim();
        entity.HandledByUserId = _currentUser.TryGetCurrentUserId();
        entity.HandledAtUtc = _timeProvider.GetUtcNow().UtcDateTime;

        _unitOfWork.Repository<ContactMessage>().Update(entity);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return MapDto(entity);
    }

    private static ContactMessageDto MapDto(ContactMessage m) => new()
    {
        ContactMessageId = m.ContactMessageId,
        FullName = m.FullName,
        PhoneNumber = m.PhoneNumber,
        Email = m.Email,
        Subject = m.Subject,
        Message = m.Message,
        Status = m.Status,
        AdminNote = m.AdminNote,
        HandledAtUtc = m.HandledAtUtc,
        CreatedAtUtc = m.CreatedAtUtc
    };
}