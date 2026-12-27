namespace BusinessLogic.DTOs.Audit
{
    /// <summary>Batch 66 — یک رکورد حسابرسی برای نمایش ادمین.</summary>
    public class AuditLogDto
    {
        public long AuditLogId { get; set; }
        public DateTime OccurredOnUtc { get; set; }

        /// <summary>کاربر انجام‌دهنده؛ null یعنی عملیات سیستمی/پس‌زمینه.</summary>
        public int? UserId { get; set; }

        public string Action { get; set; } = string.Empty;
        public string? EntityName { get; set; }
        public string? EntityId { get; set; }
        public string? IpAddress { get; set; }
        public string? Details { get; set; }
    }
}