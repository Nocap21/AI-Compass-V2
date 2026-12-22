namespace AICompass.Api.Contracts;

public sealed record UseCaseDto(
    int Id,
    string Name,
    string Slug,
    string? Description);

public sealed record UserPreferencesResponse(
    bool OnboardingCompleted,
    bool OnboardingSkipped,
    bool HasConfiguredInterests,
    bool BrowsingHistoryEnabled,
    IReadOnlyList<int> CategoryIds,
    IReadOnlyList<int> UseCaseIds,
    DateTimeOffset? UpdatedAt);

public sealed record UpdatePreferencesRequest(
    IReadOnlyList<int> CategoryIds,
    IReadOnlyList<int> UseCaseIds,
    bool? BrowsingHistoryEnabled = null);

public sealed record UpdateBrowsingHistorySettingRequest(bool Enabled);

public sealed record RecommendationItemDto(
    int Id,
    string Name,
    string Slug,
    string ShortDescription,
    string OfficialUrl,
    string? LogoUrl,
    PublicCategoryDto? Category,
    int Score);

public sealed record RecommendationsResponse(
    bool Configured,
    IReadOnlyList<RecommendationItemDto> Items);
