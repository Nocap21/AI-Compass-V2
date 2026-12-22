namespace AICompass.Api.Contracts;

public sealed record CollectionUpsertRequest(string Name, string? Description);

public sealed record CollectionSummaryDto(
    int Id,
    string Name,
    string? Description,
    int ItemCount,
    IReadOnlyList<string> ToolSlugs,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record CollectionToolItemDto(
    int Id,
    string Name,
    string Slug,
    string ShortDescription,
    string OfficialUrl,
    string? LogoUrl,
    PublicCategoryDto? Category,
    DateTimeOffset CreatedAt,
    DateTimeOffset AddedAt);

public sealed record CollectionDetailDto(
    int Id,
    string Name,
    string? Description,
    int ItemCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<CollectionToolItemDto> Items);
