using Application.Entities;

namespace BusinessLogic.DTOs.Listing
{
    public class SellerProductDto
    {
        public int ListingId { get; set; }
        public int SellerId { get; set; }
        public int VariantId { get; set; }
        public int ProductId { get; set; }
        public decimal Price { get; set; }
        public decimal? CompareAtPrice { get; set; }
        public DateTime? SaleStartsAtUtc { get; set; }
        public DateTime? SaleEndsAtUtc { get; set; }
        public SellerProductStatus Status { get; set; }
    }
}