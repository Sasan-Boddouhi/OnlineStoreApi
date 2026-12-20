using Application.Entities;
using BusinessLogic.DTOs.Qa;
using BusinessLogic.DTOs.Shared;

namespace BusinessLogic.Services.Interfaces;

/// <summary>Phase 17 (Batch 102) — مدیریت پرسش و پاسخ محصولات و بازبینی آن‌ها.</summary>
public interface IProductQaService
{
    Task<PagedResult<ProductQuestionDto>> GetPublicQuestionsAsync(
        int productId,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<ProductQuestionDto> AskQuestionAsync(
        int productId,
        int userId,
        CreateProductQuestionDto dto,
        CancellationToken cancellationToken = default);

    Task<ProductAnswerDto> AnswerQuestionAsync(
        int questionId,
        int userId,
        CreateProductAnswerDto dto,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ProductQuestionDto>> GetAdminQuestionsAsync(
        ReviewStatus? status = null,
        int pageNumber = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<ProductQuestionDto?> ModerateQuestionAsync(
        int questionId,
        bool approved,
        CancellationToken cancellationToken = default);

    Task<ProductAnswerDto?> ModerateAnswerAsync(
        int answerId,
        bool approved,
        CancellationToken cancellationToken = default);

    Task<ProductAnswerDto?> MarkAnswerHelpfulAsync(
        int answerId,
        CancellationToken cancellationToken = default);
}