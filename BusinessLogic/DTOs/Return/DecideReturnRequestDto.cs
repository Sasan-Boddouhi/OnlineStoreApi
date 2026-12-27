namespace BusinessLogic.DTOs.Return
{
    /// <summary>
    /// Batch 64 — تصمیم فروشنده/ادمین. تأیید، مرجوعی و بازگشت وجه را ثبت می‌کند؛
    /// <c>Restock</c> هر قلم مشخص می‌کند کالا قابل‌فروش است و باید به موجودی برگردد. قلمی که در فهرست نیاید
    /// به موجودی برنمی‌گردد.
    /// </summary>
    public class DecideReturnRequestDto
    {
        public bool Approved { get; set; }
        public string? Note { get; set; }
        public List<ReturnDecisionItemDto> Items { get; set; } = new();
    }

    /// <summary>تصمیم بازگشت به موجودی برای یک قلم درخواست.</summary>
    public class ReturnDecisionItemDto
    {
        public int ReturnRequestItemId { get; set; }
        public bool Restock { get; set; }
    }
}