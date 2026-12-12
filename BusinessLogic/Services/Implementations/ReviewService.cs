using Application.Common.Specifications;
using Application.Entities;
using Application.Exceptions;
using Application.Interfaces;
using AutoMapper;
using BusinessLogic.DTOs.Review;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace BusinessLogic.Services.Implementations
{
    /// <summary>
    /// Phase 5 — نظرات محصول و فروشنده.
    ///
    /// قانون سخت: نظر فقط با خرید تحویل‌شده ثبت می‌شود. بدون این قید،
    /// امتیاز محصول با نظرات بی‌اعتبار پر می‌شود و کل سیستم اعتماد از بین می‌رود.
    /// </summary>
    public sealed class ReviewService : IReviewService
    {
        private const int MaxCommentLength = 1000;

        private readonly IUnitOfWork _unitOfWork;
        private readonly IReviewRatingCacheService _ratingCache;
        private readonly IMapper _mapper;
        private readonly ILogger<ReviewService> _logger;

        public ReviewService(
            IUnitOfWork unitOfWork,
            IReviewRatingCacheService ratingCache,
            IMapper mapper,
            ILogger<ReviewService> logger)
        {
            _unitOfWork = unitOfWork;
            _ratingCache = ratingCache;
            _mapper = mapper;
            _logger = logger;
        }

        // ==================== محصول ====================

        public async Task<ProductReviewDto> AddProductReviewAsync(
            int userId,
            int productId,
            CreateProductReviewDto dto,
            CancellationToken cancellationToken = default)
        {
            ValidateRating(dto.Rating);
            ValidateComment(dto.Comment);

            var customer = await GetCustomerAsync(userId, cancellationToken);
            var product = await _unitOfWork.Repository<Product>().GetByIdAsync(productId, cancellationToken);

            if (product is null)
                throw new NotFoundException("محصول یافت نشد.", "PRODUCT_NOT_FOUND");

            // اثبات خرید: آیتم سفارش تحویل‌شده‌ای که همین محصول را دارد.
            var purchasedItem = await _unitOfWork.Repository<OrderItem>()
                .FirstOrDefaultAsync(
                    new Spec<OrderItem>()
                        .Where(oi => oi.Order.Customer.UserId == userId
                                  && oi.Order.Status == OrderStatus.Delivered
                                  && oi.Listing.Variant.ProductId == productId)
                        .OrderByDescending(oi => oi.OrderItemId),
                    cancellationToken);

            if (purchasedItem is null)
                throw new BusinessException(
                    "ثبت نظر فقط برای محصولاتی ممکن است که سفارش آن‌ها تحویل شده باشد.",
                    "REVIEW_REQUIRES_DELIVERED_PURCHASE");

            var alreadyReviewed = await _unitOfWork.Repository<ProductReview>().AnyAsync(
                new Spec<ProductReview>()
                    .Where(r => r.ProductId == productId && r.CustomerId == customer.CustomerId),
                cancellationToken);

            if (alreadyReviewed)
                throw new ConflictException("برای این محصول قبلاً نظر ثبت کرده‌اید.", "REVIEW_ALREADY_EXISTS");

            var review = new ProductReview
            {
                ProductId = productId,
                CustomerId = customer.CustomerId,
                OrderItemId = purchasedItem.OrderItemId,
                Comment = string.IsNullOrWhiteSpace(dto.Comment) ? null : dto.Comment.Trim(),
                Status = ReviewStatus.Pending
            };

            review.SetRating(dto.Rating);

            await _unitOfWork.Repository<ProductReview>().AddAsync(review, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Product review {ReviewId} created for product {ProductId} by customer {CustomerId}",
                review.ProductReviewId, productId, customer.CustomerId);

            var reviewDto = _mapper.Map<ProductReviewDto>(review);
            reviewDto.CustomerName = BuildName(customer.User);
            return reviewDto;
        }

        public async Task<PagedResult<ProductReviewDto>> GetProductReviewsAsync(
            int productId,
            int pageNumber = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default)
        {
            (pageNumber, pageSize) = NormalizePage(pageNumber, pageSize);
            var spec = new Spec<ProductReview>()
                .Where(r => r.ProductId == productId && r.Status == ReviewStatus.Approved)
                .OrderByDescending(r => r.CreatedOn);

            var repository = _unitOfWork.Repository<ProductReview>();
            var total = await repository.CountAsync(spec, cancellationToken);
            var reviews = await repository.ListAsync(spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

            var names = await LoadCustomerNamesAsync(reviews.Select(r => r.CustomerId), cancellationToken);

            return new PagedResult<ProductReviewDto>
            {
                Items = reviews.Select(r =>
                {
                    var dto = _mapper.Map<ProductReviewDto>(r);
                    dto.CustomerName = names.GetValueOrDefault(r.CustomerId, string.Empty);
                    return dto;
                }).ToList(),
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalCount = total
            };
        }

        // ==================== فروشنده ====================

        public async Task<SellerReviewDto> AddSellerReviewAsync(
            int userId,
            int sellerId,
            CreateSellerReviewDto dto,
            CancellationToken cancellationToken = default)
        {
            ValidateRating(dto.Rating);
            ValidateComment(dto.Comment);

            var customer = await GetCustomerAsync(userId, cancellationToken);

            var seller = await _unitOfWork.Repository<Seller>().GetByIdAsync(sellerId, cancellationToken);
            if (seller is null)
                throw new NotFoundException("فروشنده یافت نشد.", "SELLER_NOT_FOUND");

            var purchased = await _unitOfWork.Repository<OrderItem>()
                .AnyAsync(
                    new Spec<OrderItem>()
                        .Where(oi => oi.Order.Customer.UserId == userId
                                  && oi.Order.Status == OrderStatus.Delivered
                                  && oi.Listing.SellerId == sellerId),
                    cancellationToken);

            if (!purchased)
                throw new BusinessException(
                    "ثبت نظر برای فروشنده فقط پس از تحویل سفارش او ممکن است.",
                    "REVIEW_REQUIRES_DELIVERED_PURCHASE");

            var alreadyReviewed = await _unitOfWork.Repository<SellerReview>().AnyAsync(
                new Spec<SellerReview>()
                    .Where(r => r.SellerId == sellerId && r.CustomerId == customer.CustomerId),
                cancellationToken);

            if (alreadyReviewed)
                throw new ConflictException("برای این فروشنده قبلاً نظر ثبت کرده‌اید.", "REVIEW_ALREADY_EXISTS");

            var review = new SellerReview
            {
                SellerId = sellerId,
                CustomerId = customer.CustomerId,
                Comment = string.IsNullOrWhiteSpace(dto.Comment) ? null : dto.Comment.Trim(),
                Status = ReviewStatus.Pending
            };

            review.SetRating(dto.Rating);

            await _unitOfWork.Repository<SellerReview>().AddAsync(review, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            _logger.LogInformation(
                "Seller review {ReviewId} created for seller {SellerId} by customer {CustomerId}",
                review.SellerReviewId, sellerId, customer.CustomerId);

            var reviewDto = _mapper.Map<SellerReviewDto>(review);
            reviewDto.CustomerName = BuildName(customer.User);
            return reviewDto;
        }

        public async Task<PagedResult<SellerReviewDto>> GetSellerReviewsAsync(
            int sellerId,
            int pageNumber = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default)
        {
            (pageNumber, pageSize) = NormalizePage(pageNumber, pageSize);
            var spec = new Spec<SellerReview>()
                .Where(r => r.SellerId == sellerId && r.Status == ReviewStatus.Approved)
                .OrderByDescending(r => r.CreatedOn);

            var repository = _unitOfWork.Repository<SellerReview>();
            var total = await repository.CountAsync(spec, cancellationToken);
            var reviews = await repository.ListAsync(spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

            var names = await LoadCustomerNamesAsync(reviews.Select(r => r.CustomerId), cancellationToken);

            return new PagedResult<SellerReviewDto>
            {
                Items = reviews.Select(r =>
                {
                    var dto = _mapper.Map<SellerReviewDto>(r);
                    dto.CustomerName = names.GetValueOrDefault(r.CustomerId, string.Empty);
                    return dto;
                }).ToList(),
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalCount = total
            };
        }

        // ==================== بازبینی ====================

        public async Task ApproveProductReviewAsync(int reviewId, CancellationToken cancellationToken = default)
        {
            var review = await _unitOfWork.Repository<ProductReview>().GetByIdAsync(reviewId, cancellationToken);
            if (review is null)
                throw new NotFoundException("نظر یافت نشد.", "REVIEW_NOT_FOUND");

            if (review.Status == ReviewStatus.Approved)
                return;

            review.Status = ReviewStatus.Approved;
            _unitOfWork.Repository<ProductReview>().Update(review);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            // Phase 9 (R33): کش امتیاز باید فوراً تازه شود، وگرنه صفحهٔ محصول
            // عدد قدیمی را نشان می‌دهد و هیچ خطایی هم رخ نمی‌دهد.
            await _ratingCache.RecalculateProductAsync(review.ProductId, cancellationToken);

            _logger.LogInformation("Product review {ReviewId} approved", reviewId);
        }

        public async Task RejectProductReviewAsync(int reviewId, CancellationToken cancellationToken = default)
        {
            var review = await _unitOfWork.Repository<ProductReview>().GetByIdAsync(reviewId, cancellationToken);
            if (review is null)
                throw new NotFoundException("نظر یافت نشد.", "REVIEW_NOT_FOUND");

            if (review.Status == ReviewStatus.Rejected)
                return;

            review.Status = ReviewStatus.Rejected;
            _unitOfWork.Repository<ProductReview>().Update(review);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            await _ratingCache.RecalculateProductAsync(review.ProductId, cancellationToken);

            _logger.LogInformation("Product review {ReviewId} rejected", reviewId);
        }

        public async Task DeleteProductReviewAsync(int reviewId, CancellationToken cancellationToken = default)
        {
            var review = await _unitOfWork.Repository<ProductReview>().GetByIdAsync(reviewId, cancellationToken);
            if (review is null)
                throw new NotFoundException("نظر یافت نشد.", "REVIEW_NOT_FOUND");

            var wasApproved = review.Status == ReviewStatus.Approved;
            var productId = review.ProductId;

            _unitOfWork.Repository<ProductReview>().Delete(review);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            if (wasApproved)
            {
                await _ratingCache.RecalculateProductAsync(productId, cancellationToken);
            }

            _logger.LogInformation("Product review {ReviewId} deleted", reviewId);
        }

        public async Task ApproveSellerReviewAsync(int reviewId, CancellationToken cancellationToken = default)
        {
            var review = await _unitOfWork.Repository<SellerReview>().GetByIdAsync(reviewId, cancellationToken);
            if (review is null)
                throw new NotFoundException("نظر یافت نشد.", "REVIEW_NOT_FOUND");

            if (review.Status == ReviewStatus.Approved)
                return;

            review.Status = ReviewStatus.Approved;
            _unitOfWork.Repository<SellerReview>().Update(review);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            await _ratingCache.RecalculateSellerAsync(review.SellerId, cancellationToken);

            _logger.LogInformation("Seller review {ReviewId} approved", reviewId);
        }

        public async Task RejectSellerReviewAsync(int reviewId, CancellationToken cancellationToken = default)
        {
            var review = await _unitOfWork.Repository<SellerReview>().GetByIdAsync(reviewId, cancellationToken);
            if (review is null)
                throw new NotFoundException("نظر یافت نشد.", "REVIEW_NOT_FOUND");

            if (review.Status == ReviewStatus.Rejected)
                return;

            review.Status = ReviewStatus.Rejected;
            _unitOfWork.Repository<SellerReview>().Update(review);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            await _ratingCache.RecalculateSellerAsync(review.SellerId, cancellationToken);

            _logger.LogInformation("Seller review {ReviewId} rejected", reviewId);
        }

        public async Task DeleteSellerReviewAsync(int reviewId, CancellationToken cancellationToken = default)
        {
            var review = await _unitOfWork.Repository<SellerReview>().GetByIdAsync(reviewId, cancellationToken);
            if (review is null)
                throw new NotFoundException("نظر یافت نشد.", "REVIEW_NOT_FOUND");

            var wasApproved = review.Status == ReviewStatus.Approved;
            var sellerId = review.SellerId;

            _unitOfWork.Repository<SellerReview>().Delete(review);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            if (wasApproved)
            {
                await _ratingCache.RecalculateSellerAsync(sellerId, cancellationToken);
            }

            _logger.LogInformation("Seller review {ReviewId} deleted", reviewId);
        }

        public async Task<PagedResult<ProductReviewDto>> GetPendingProductReviewsAsync(int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default)
        {
            (pageNumber, pageSize) = NormalizePage(pageNumber, pageSize);
            var spec = new Spec<ProductReview>()
                .Where(r => r.Status == ReviewStatus.Pending)
                .OrderByDescending(r => r.CreatedOn);

            var repository = _unitOfWork.Repository<ProductReview>();
            var total = await repository.CountAsync(spec, cancellationToken);
            var reviews = await repository.ListAsync(spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

            var names = await LoadCustomerNamesAsync(reviews.Select(r => r.CustomerId), cancellationToken);

            return new PagedResult<ProductReviewDto>
            {
                Items = reviews.Select(r =>
                {
                    var dto = _mapper.Map<ProductReviewDto>(r);
                    dto.CustomerName = names.GetValueOrDefault(r.CustomerId, string.Empty);
                    return dto;
                }).ToList(),
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalCount = total
            };
        }

        public async Task<PagedResult<SellerReviewDto>> GetPendingSellerReviewsAsync(int pageNumber = 1, int pageSize = 20, CancellationToken cancellationToken = default)
        {
            (pageNumber, pageSize) = NormalizePage(pageNumber, pageSize);
            var spec = new Spec<SellerReview>()
                .Where(r => r.Status == ReviewStatus.Pending)
                .OrderByDescending(r => r.CreatedOn);

            var repository = _unitOfWork.Repository<SellerReview>();
            var total = await repository.CountAsync(spec, cancellationToken);
            var reviews = await repository.ListAsync(spec.ApplyPaging((pageNumber - 1) * pageSize, pageSize), cancellationToken);

            var names = await LoadCustomerNamesAsync(reviews.Select(r => r.CustomerId), cancellationToken);

            return new PagedResult<SellerReviewDto>
            {
                Items = reviews.Select(r =>
                {
                    var dto = _mapper.Map<SellerReviewDto>(r);
                    dto.CustomerName = names.GetValueOrDefault(r.CustomerId, string.Empty);
                    return dto;
                }).ToList(),
                PageNumber = pageNumber,
                PageSize = pageSize,
                TotalCount = total
            };
        }

        // ==================== ابزار داخلی ====================

        private async Task<Customer> GetCustomerAsync(int userId, CancellationToken cancellationToken)
        {
            var customer = await _unitOfWork.Repository<Customer>()
                .FirstOrDefaultAsync(
                    new Spec<Customer>()
                        .Where(c => c.UserId == userId)
                        .Include(c => c.User),
                    cancellationToken);

            if (customer is null)
                throw new NotFoundException("پروفایل مشتری یافت نشد.", "CUSTOMER_NOT_FOUND");

            return customer;
        }

        /// <summary>
        /// نام مشتریان جداگانه بارگذاری می‌شود چون Spec فعلی Include تودرتو ندارد
        /// (Customer.User نیاز به دو سطح دارد).
        /// </summary>
        private async Task<Dictionary<int, string>> LoadCustomerNamesAsync(
            IEnumerable<int> customerIds,
            CancellationToken cancellationToken)
        {
            var ids = customerIds.Distinct().ToList();
            if (ids.Count == 0)
                return new Dictionary<int, string>();

            var customers = await _unitOfWork.Repository<Customer>()
                .ListAsync(
                    new Spec<Customer>()
                        .Where(c => ids.Contains(c.CustomerId))
                        .Include(c => c.User),
                    cancellationToken);

            return customers.ToDictionary(c => c.CustomerId, c => BuildName(c.User));
        }

        private static string BuildName(User? user) =>
            user is null ? string.Empty : $"{user.FirstName} {user.LastName}".Trim();

        private static void ValidateRating(int rating)
        {
            if (rating < ProductReview.MinRating || rating > ProductReview.MaxRating)
                throw new BusinessException(
                    $"امتیاز باید بین {ProductReview.MinRating} و {ProductReview.MaxRating} باشد.",
                    "INVALID_RATING");
        }

        private static void ValidateComment(string? comment)
        {
            if (comment is not null && comment.Length > MaxCommentLength)
                throw new BusinessException(
                    $"متن نظر حداکثر {MaxCommentLength} کاراکتر است.", "COMMENT_TOO_LONG");
        }

        /// <summary>Batch 59: صفحه‌بندی یکسان برای همهٔ فهرست‌ها؛ سقف ۱۰۰.</summary>
        private static (int PageNumber, int PageSize) NormalizePage(int pageNumber, int pageSize)
            => (Math.Max(1, pageNumber), Math.Clamp(pageSize <= 0 ? 20 : pageSize, 1, 100));
    }
}