namespace Application.Entities
{
    /// <summary>
    /// Batch 72 — وضعیت بازبینی نظر. در دیتابیس عدد ذخیره می‌شود (Pending = 0) و از طریق API رشته است.
    /// فقط <see cref="Approved"/> در فهرست عمومی و کش امتیاز شمرده می‌شود؛ <see cref="Rejected"/> در صف بازبینی نمی‌آید.
    /// </summary>
    public enum ReviewStatus
    {
        Pending = 0,
        Approved = 1,
        Rejected = 2
    }
}
