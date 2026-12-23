using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AICompass.Api.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AICompass.Api.Services.Acquisition;

public static class SlugHelper
{
    public static string Slugify(string name, int maxLength, string fallback)
    {
        var normalized = name.Normalize(NormalizationForm.FormD);
        var ascii = new string(normalized
            .Where(c => char.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .ToArray());
        var slug = Regex.Replace(ascii.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (slug.Length == 0)
        {
            slug = fallback;
        }

        return slug.Length > maxLength ? slug[..maxLength].TrimEnd('-') : slug;
    }

    public static async Task<string> CreateUniqueToolSlugAsync(
        AICompassDbContext dbContext,
        string name,
        CancellationToken cancellationToken)
    {
        var root = Slugify(name, 200, "ai-tool");
        var slug = root;
        for (var suffix = 2; await dbContext.AiTools.AnyAsync(tool => tool.Slug == slug, cancellationToken); suffix++)
        {
            var ending = $"-{suffix}";
            slug = $"{root[..Math.Min(root.Length, 200 - ending.Length)].TrimEnd('-')}{ending}";
        }

        return slug;
    }

    public static bool IsUniqueConstraintCollision(DbUpdateException exception, string indexName) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 } sqlException &&
        sqlException.Message.Contains(indexName, StringComparison.OrdinalIgnoreCase);
}
