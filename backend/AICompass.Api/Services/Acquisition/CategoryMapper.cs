using AICompass.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AICompass.Api.Services.Acquisition;

public sealed record ActiveCategoryInfo(int Id, string Name, string Slug);

public interface ICategoryMapper
{
    Task<IReadOnlyList<ActiveCategoryInfo>> LoadActiveCategoriesAsync(CancellationToken cancellationToken);

    int? MatchCategoryId(
        string? categoryHint,
        IReadOnlyList<string>? tags,
        IReadOnlyList<ActiveCategoryInfo> activeCategories);

    Task<int?> MatchCategoryIdAsync(
        string? categoryHint,
        IReadOnlyList<string>? tags,
        CancellationToken cancellationToken);
}

public sealed class CategoryMapper(AICompassDbContext dbContext) : ICategoryMapper
{
    public async Task<IReadOnlyList<ActiveCategoryInfo>> LoadActiveCategoriesAsync(CancellationToken cancellationToken) =>
        await dbContext.Categories
            .AsNoTracking()
            .Where(category => category.IsActive)
            .Select(category => new ActiveCategoryInfo(category.Id, category.Name, category.Slug))
            .ToListAsync(cancellationToken);

    public async Task<int?> MatchCategoryIdAsync(
        string? categoryHint,
        IReadOnlyList<string>? tags,
        CancellationToken cancellationToken)
    {
        var candidates = CollectCandidates(categoryHint, tags);
        if (candidates.Count == 0)
        {
            return null;
        }

        var activeCategories = await LoadActiveCategoriesAsync(cancellationToken);
        return MatchCategoryId(candidates, activeCategories);
    }

    public int? MatchCategoryId(
        string? categoryHint,
        IReadOnlyList<string>? tags,
        IReadOnlyList<ActiveCategoryInfo> activeCategories)
    {
        var candidates = CollectCandidates(categoryHint, tags);
        if (candidates.Count == 0 || activeCategories.Count == 0)
        {
            return null;
        }

        return MatchCategoryId(candidates, activeCategories);
    }

    private static List<string> CollectCandidates(string? categoryHint, IReadOnlyList<string>? tags)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(categoryHint))
        {
            candidates.Add(categoryHint);
        }

        if (tags is { Count: > 0 })
        {
            candidates.AddRange(tags.Where(t => !string.IsNullOrWhiteSpace(t)));
        }

        return candidates;
    }

    private static int? MatchCategoryId(
        IReadOnlyList<string> candidates,
        IReadOnlyList<ActiveCategoryInfo> activeCategories)
    {
        if (activeCategories.Count == 0)
        {
            return null;
        }

        foreach (var candidate in candidates)
        {
            var normalizedText = NormalizeText(candidate);
            var normalizedSlug = SlugHelper.Slugify(candidate, 160, string.Empty);

            foreach (var category in activeCategories)
            {
                if (NormalizeText(category.Name) == normalizedText ||
                    (!string.IsNullOrEmpty(normalizedSlug) &&
                     category.Slug.Equals(normalizedSlug, StringComparison.OrdinalIgnoreCase)))
                {
                    return category.Id;
                }
            }
        }

        return null;
    }

    private static string NormalizeText(string value) =>
        string.Join(' ', value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .ToLowerInvariant();
}
