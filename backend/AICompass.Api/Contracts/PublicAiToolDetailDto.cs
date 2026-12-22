namespace AICompass.Api.Contracts;

public sealed record PublicAiToolDetailDto(
    int Id,
    string Name,
    string Slug,
    string ShortDescription,
    string? Description,
    string OfficialUrl,
    string? LogoUrl,
    PublicCategoryDto? Category);
