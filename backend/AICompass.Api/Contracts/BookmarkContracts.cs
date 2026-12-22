namespace AICompass.Api.Contracts;

public sealed record BookmarkItemDto(
    int Id,
    string Name,
    string Slug,
    string ShortDescription,
    string OfficialUrl,
    string? LogoUrl,
    PublicCategoryDto? Category,
    DateTimeOffset CreatedAt,
    DateTimeOffset BookmarkedAt);

public sealed record BookmarkStatusResponse(
    string ToolSlug,
    bool IsBookmarked,
    DateTimeOffset? BookmarkedAt);

public sealed record BookmarkImportRequest(IReadOnlyList<string> Slugs);

public sealed record BookmarkImportResponse(
    int ImportedCount,
    int AlreadyBookmarkedCount,
    IReadOnlyList<string> IgnoredSlugs,
    IReadOnlyList<BookmarkItemDto> Bookmarks);
