using Application.Entities;

namespace BusinessLogic.DTOs.Listing
{
    public class UpdateSellerProductDto
    {
        public decimal Price { get; set; }
        public decimal? CompareAtPrice { get; set; }
        public DateTime? SaleStartsAtUtc { get; set; }
        public DateTime? SaleEndsAtUtc { get; set; }
        public SellerProductStatus Status { get; set; }
    }
}