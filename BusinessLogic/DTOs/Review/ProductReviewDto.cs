namespace BusinessLogic.DTOs.Review
{
    public class ProductReviewDto
    {
        public int ProductReviewId { get; set; }
        public int ProductId { get; set; }
        public int CustomerId { get; set; }
        public string CustomerName { get; set; } = null!;
        public int Rating { get; set; }
        public string? Comment { get; set; }
        /// <summary>Batch 72: "Pending"، "Approved" یا "Rejected".</summary>
        public Application.Entities.ReviewStatus Status { get; set; }
        /// <summary>برای یک نسخه حفظ شد؛ معادل <c>Status == Approved</c> است.</summary>
        public bool IsApproved { get; set; }
        public DateTime CreatedOn { get; set; }
    }
}