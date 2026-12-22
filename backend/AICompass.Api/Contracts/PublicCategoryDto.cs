namespace AICompass.Api.Contracts;

public sealed record PublicCategoryDto(
    int Id,
    string Name,
    string Slug,
    string? Description);
