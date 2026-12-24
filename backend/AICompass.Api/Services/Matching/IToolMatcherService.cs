using AICompass.Api.Contracts;

namespace AICompass.Api.Services.Matching;

public sealed record ToolMatchUseCaseInfo(
    string Name,
    string Slug,
    string? Description);

public sealed record ToolMatchCandidate(
    int Id,
    string Name,
    string Slug,
    string ShortDescription,
    string? Description,
    string OfficialUrl,
    string? LogoUrl,
    PublicCategoryDto? Category,
    IReadOnlyList<ToolMatchUseCaseInfo> UseCases,
    DateTimeOffset? PublishedAt,
    DateTimeOffset CreatedAt);

public interface IToolMatcherService
{
    ToolMatchResponse Match(string query, IReadOnlyList<ToolMatchCandidate> candidates);
}

public interface IToolMatchCatalogService
{
    Task<ToolMatchResponse> FindMatchesAsync(string query, CancellationToken cancellationToken);
}
