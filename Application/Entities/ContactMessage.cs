using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Application.Entities;

/// <summary>Phase 17 (Batch 108) — پیام‌های فرم «تماس با ما»ی ویترین فروشگاه.</summary>
[Table("ContactMessage")]
public class ContactMessage
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public int ContactMessageId { get; set; }

    [Required]
    [MaxLength(120)]
    public string FullName { get; set; } = string.Empty;

    [MaxLength(20)]
    public string? PhoneNumber { get; set; }

    [MaxLength(200)]
    public string? Email { get; set; }

    [Required]
    [MaxLength(200)]
    public string Subject { get; set; } = string.Empty;

    [Required]
    [MaxLength(3000)]
    public string Message { get; set; } = string.Empty;

    public ContactMessageStatus Status { get; set; } = ContactMessageStatus.New;

    [MaxLength(2000)]
    public string? AdminNote { get; set; }

    public int? HandledByUserId { get; set; }

    public DateTime? HandledAtUtc { get; set; }

    public DateTime CreatedAtUtc { get; set; }
}

public enum ContactMessageStatus
{
    New = 0,
    InProgress = 1,
    Replied = 2,
    Closed = 3
}