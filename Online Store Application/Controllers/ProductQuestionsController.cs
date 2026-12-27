using Application.Entities;
using Application.Interfaces;
using Asp.Versioning;
using BusinessLogic.DTOs.Qa;
using BusinessLogic.DTOs.Shared;
using BusinessLogic.Services.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Online_Store_Application.Controllers;

/// <summary>Phase 17 (Batch 102) — پرسش و پاسخ محصولات (Q&amp;A) و بازبینی توسط ادمین.</summary>
[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
public class ProductQuestionsController : ControllerBase
{
    private readonly IProductQaService _qa;
    private readonly ICurrentUserService _currentUser;

    public ProductQuestionsController(IProductQaService qa, ICurrentUserService currentUser)
    {
        _qa = qa;
        _currentUser = currentUser;
    }

    /// <summary>دریافت پرسش‌ها و پاسخ‌های تأییدشدهٔ یک محصول.</summary>
    [HttpGet("products/{productId:int}/questions")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(PagedResult<ProductQuestionDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ProductQuestionDto>>> GetPublicQuestions(
        int productId,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await _qa.GetPublicQuestionsAsync(productId, pageNumber, pageSize, cancellationToken));

    /// <summary>ثبت پرسش جدید برای یک محصول.</summary>
    [HttpPost("products/{productId:int}/questions")]
    [Authorize]
    [ProducesResponseType(typeof(ProductQuestionDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProductQuestionDto>> AskQuestion(
        int productId,
        [FromBody] CreateProductQuestionDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _qa.AskQuestionAsync(productId, _currentUser.GetCurrentUserId(), dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    /// <summary>ثبت پاسخ برای یک پرسش (پاسخ مدیر کاتالوگ/فروشنده با نشان رسمی و تأیید خودکار ثبت می‌شود).</summary>
    [HttpPost("questions/{questionId:int}/answers")]
    [Authorize]
    [ProducesResponseType(typeof(ProductAnswerDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ProductAnswerDto>> AnswerQuestion(
        int questionId,
        [FromBody] CreateProductAnswerDto dto,
        CancellationToken cancellationToken)
    {
        var created = await _qa.AnswerQuestionAsync(questionId, _currentUser.GetCurrentUserId(), dto, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    /// <summary>ثبت رأی «مفید بود» برای یک پاسخ تأییدشده.</summary>
    [HttpPost("answers/{answerId:int}/helpful")]
    [Authorize]
    [ProducesResponseType(typeof(ProductAnswerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductAnswerDto>> MarkAnswerHelpful(int answerId, CancellationToken cancellationToken)
    {
        var updated = await _qa.MarkAnswerHelpfulAsync(answerId, cancellationToken);
        return updated is null ? NotFound() : Ok(updated);
    }

    /// <summary>صف بازبینی پرسش‌ها برای پنل ادمین.</summary>
    [HttpGet("admin/questions")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(PagedResult<ProductQuestionDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ProductQuestionDto>>> GetAdminQuestions(
        [FromQuery] ReviewStatus? status = null,
        [FromQuery] int pageNumber = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
        => Ok(await _qa.GetAdminQuestionsAsync(status, pageNumber, pageSize, cancellationToken));

    /// <summary>تأیید یا رد یک پرسش توسط ادمین.</summary>
    [HttpPost("admin/questions/{questionId:int}/moderate")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ProductQuestionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductQuestionDto>> ModerateQuestion(
        int questionId,
        [FromBody] ModerateQaDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _qa.ModerateQuestionAsync(questionId, dto.Approved, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }

    /// <summary>تأیید یا رد یک پاسخ توسط ادمین.</summary>
    [HttpPost("admin/answers/{answerId:int}/moderate")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ProductAnswerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductAnswerDto>> ModerateAnswer(
        int answerId,
        [FromBody] ModerateQaDto dto,
        CancellationToken cancellationToken)
    {
        var result = await _qa.ModerateAnswerAsync(answerId, dto.Approved, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }
}