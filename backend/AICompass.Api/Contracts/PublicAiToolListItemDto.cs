namespace AICompass.Api.Contracts;

public sealed record PublicAiToolListItemDto(
    int Id,
    string Name,
    string Slug,
    string ShortDescription,
    string OfficialUrl,
    string? LogoUrl,
    PublicCategoryDto? Category,
    DateTimeOffset CreatedAt);
