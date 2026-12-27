namespace BusinessLogic.DTOs.Return
{
    /// <summary>
    /// Batch 64 — ثبت درخواست مرجوعی برای یک بستهٔ تحویل‌شده. مشتری فقط اقلام همان بسته را انتخاب می‌کند.
    /// </summary>
    public class CreateReturnRequestDto
    {
        /// <summary>بستهٔ (گروه فروشنده) تحویل‌شده‌ای که اقلام از آن مرجوع می‌شوند.</summary>
        public int OrderSellerGroupId { get; set; }

        public string Reason { get; set; } = string.Empty;

        public List<CreateReturnRequestItemDto> Items { get; set; } = new();
    }

    /// <summary>یک قلم درخواست مرجوعی؛ مقدار می‌تواند کمتر از مقدار خریداری‌شده باشد.</summary>
    public class CreateReturnRequestItemDto
    {
        public int OrderItemId { get; set; }
        public decimal Quantity { get; set; }
    }
}