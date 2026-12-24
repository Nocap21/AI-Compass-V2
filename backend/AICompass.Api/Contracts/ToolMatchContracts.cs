using System.ComponentModel.DataAnnotations;

namespace AICompass.Api.Contracts;

public sealed class ToolMatchRequest
{
    [Required(ErrorMessage = "Describe what you need the AI tool to do.")]
    [StringLength(500, ErrorMessage = "Description cannot exceed 500 characters.")]
    public string Query { get; init; } = string.Empty;
}

public sealed record MatchedAiToolDto(
    int Id,
    string Name,
    string Slug,
    string ShortDescription,
    string OfficialUrl,
    string? LogoUrl,
    PublicCategoryDto? Category,
    IReadOnlyList<string> MatchedUseCases,
    IReadOnlyList<string> MatchReasons);

public sealed record ToolMatchResponse(
    string Query,
    IReadOnlyList<MatchedAiToolDto> Items);
