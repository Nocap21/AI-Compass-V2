using AICompass.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AICompass.Api.Services.Acquisition;

public interface ICategoryMapper
{
    Task<int?> MatchCategoryIdAsync(
        string? categoryHint,
        IReadOnlyList<string>? tags,
        CancellationToken cancellationToken);
}

public sealed class CategoryMapper(AICompassDbContext dbContext) : ICategoryMapper
{
    public async Task<int?> MatchCategoryIdAsync(
        string? categoryHint,
        IReadOnlyList<string>? tags,
        CancellationToken cancellationToken)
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

        if (candidates.Count == 0)
        {
            return null;
        }

        var activeCategories = await dbContext.Categories
            .AsNoTracking()
            .Where(category => category.IsActive)
            .Select(category => new { category.Id, category.Name, category.Slug })
            .ToListAsync(cancellationToken);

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
