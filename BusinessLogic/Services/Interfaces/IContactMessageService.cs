using Application.Entities;
using BusinessLogic.DTOs.Contact;
using BusinessLogic.DTOs.Shared;
using System.Threading;
using System.Threading.Tasks;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 17 (Batch 108): ثبت و مدیریت پیام‌های فرم تماس با ما.</summary>
public interface IContactMessageService
{
    Task<ContactMessageDto> SubmitAsync(CreateContactMessageDto dto, CancellationToken cancellationToken = default);
    Task<PagedResult<ContactMessageDto>> GetAllAsync(ContactMessageStatus? status, int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default);
    Task<ContactMessageDto?> UpdateStatusAsync(int id, UpdateContactMessageDto dto, CancellationToken cancellationToken = default);
}