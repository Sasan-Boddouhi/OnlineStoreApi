using Application.Entities;
using System;

namespace BusinessLogic.DTOs.Contact;

/// <summary>Phase 17 (Batch 108): ثبت پیام جدید در فرم تماس با ما.</summary>
public sealed class CreateContactMessageDto
{
    public string FullName { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string? Email { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
}

public sealed class ContactMessageDto
{
    public int ContactMessageId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public string? Email { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public ContactMessageStatus Status { get; set; }
    public string? AdminNote { get; set; }
    public DateTime? HandledAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class UpdateContactMessageDto
{
    public ContactMessageStatus Status { get; set; }
    public string? AdminNote { get; set; }
}