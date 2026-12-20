using Application.Entities;

namespace BusinessLogic.DTOs.Qa;

public sealed class ProductAnswerDto
{
    public int ProductAnswerId { get; set; }
    public int ProductQuestionId { get; set; }
    public string AuthorName { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public bool IsOfficial { get; set; }
    public ReviewStatus Status { get; set; }
    public int HelpfulCount { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public sealed class ProductQuestionDto
{
    public int ProductQuestionId { get; set; }
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string AuthorName { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public ReviewStatus Status { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public List<ProductAnswerDto> Answers { get; set; } = new();
}

public sealed class CreateProductQuestionDto
{
    public string Body { get; set; } = string.Empty;
}

public sealed class CreateProductAnswerDto
{
    public string Body { get; set; } = string.Empty;
}

public sealed class ModerateQaDto
{
    public bool Approved { get; set; }
}