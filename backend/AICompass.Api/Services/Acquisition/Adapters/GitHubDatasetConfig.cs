using System.Text.RegularExpressions;

namespace AICompass.Api.Services.Acquisition.Adapters;

public sealed class GitHubDatasetFieldMapping
{
    public string? Name { get; init; }
    public string? OfficialUrl { get; init; }
    public string? ShortDescription { get; init; }
    public string? Description { get; init; }
    public string? LogoUrl { get; init; }
    public string? Category { get; init; }
    public string? Tags { get; init; }
    public string? ExternalReferenceId { get; init; }
    public string? Pricing { get; init; }
    public string? SourceUrl { get; init; }
}

public sealed class GitHubDatasetConfig
{
    private static readonly Regex OwnerRegex = new("^[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?$", RegexOptions.Compiled);
    private static readonly Regex RepoRegex = new("^[A-Za-z0-9._-]{1,100}$", RegexOptions.Compiled);
    private static readonly Regex RefRegex = new("^[A-Za-z0-9._/-]{1,100}$", RegexOptions.Compiled);
    private static readonly Regex FieldPathRegex = new("^[A-Za-z0-9_.-]{1,100}$", RegexOptions.Compiled);

    public string Owner { get; init; } = string.Empty;
    public string Repository { get; init; } = string.Empty;
    public string FilePath { get; init; } = string.Empty;
    public string BranchOrRef { get; init; } = "main";
    public string? Format { get; init; }
    public string RetrievalMethod { get; init; } = "raw";
    public string? ItemsPath { get; init; }
    public bool EnrichFromHtml { get; init; }
    public GitHubDatasetFieldMapping? FieldMapping { get; init; }

    public bool TryValidate(out string? errorMessage, out string resolvedFormat, out string resolvedRetrievalMethod)
    {
        resolvedFormat = string.Empty;
        resolvedRetrievalMethod = string.Empty;

        if (string.IsNullOrWhiteSpace(Owner) || !OwnerRegex.IsMatch(Owner.Trim()))
        {
            errorMessage = "GitHub repository owner is invalid.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(Repository) || !RepoRegex.IsMatch(Repository.Trim()) || Repository.Contains("..", StringComparison.Ordinal))
        {
            errorMessage = "GitHub repository name is invalid.";
            return false;
        }

        var path = FilePath.Trim();
        if (string.IsNullOrWhiteSpace(path) ||
            path.StartsWith('/') ||
            path.Contains('\\') ||
            path.Contains("..", StringComparison.Ordinal) ||
            path.Contains('?') ||
            path.Contains('#'))
        {
            errorMessage = "GitHub dataset file path must be a safe relative file path.";
            return false;
        }

        var branch = string.IsNullOrWhiteSpace(BranchOrRef) ? "main" : BranchOrRef.Trim();
        if (!RefRegex.IsMatch(branch) || branch.Contains("..", StringComparison.Ordinal) || branch.StartsWith('/') || branch.EndsWith('/'))
        {
            errorMessage = "GitHub branch or ref is invalid.";
            return false;
        }

        var format = string.IsNullOrWhiteSpace(Format)
            ? InferFormatFromPath(path)
            : Format.Trim().ToLowerInvariant();

        if (format is not ("json" or "toml"))
        {
            errorMessage = "GitHub dataset format must be 'json' or 'toml'.";
            return false;
        }

        var retrieval = string.IsNullOrWhiteSpace(RetrievalMethod) ? "raw" : RetrievalMethod.Trim().ToLowerInvariant();
        if (retrieval is not ("raw" or "api"))
        {
            errorMessage = "GitHub retrieval method must be 'raw' or 'api'.";
            return false;
        }

        if (!string.IsNullOrWhiteSpace(ItemsPath) && !IsSafeFieldPath(ItemsPath))
        {
            errorMessage = "ItemsPath contains unsupported characters or exceeds maximum nesting depth.";
            return false;
        }

        if (FieldMapping is not null)
        {
            var mappingPaths = new[]
            {
                FieldMapping.Name,
                FieldMapping.OfficialUrl,
                FieldMapping.ShortDescription,
                FieldMapping.Description,
                FieldMapping.LogoUrl,
                FieldMapping.Category,
                FieldMapping.Tags,
                FieldMapping.ExternalReferenceId,
                FieldMapping.Pricing,
                FieldMapping.SourceUrl,
            };

            foreach (var mapping in mappingPaths)
            {
                if (!string.IsNullOrWhiteSpace(mapping) && !IsSafeFieldPath(mapping))
                {
                    errorMessage = "FieldMapping contains an unsupported or unsafe field path.";
                    return false;
                }
            }
        }

        resolvedFormat = format;
        resolvedRetrievalMethod = retrieval;
        errorMessage = null;
        return true;
    }

    public string BuildRawUrl()
    {
        var branch = string.IsNullOrWhiteSpace(BranchOrRef) ? "main" : BranchOrRef.Trim();
        var escapedPath = EscapePathSegments(FilePath.Trim());
        return $"https://raw.githubusercontent.com/{Uri.EscapeDataString(Owner.Trim())}/{Uri.EscapeDataString(Repository.Trim())}/{Uri.EscapeDataString(branch)}/{escapedPath}";
    }

    public string BuildApiContentsUrl()
    {
        var branch = string.IsNullOrWhiteSpace(BranchOrRef) ? "main" : BranchOrRef.Trim();
        var escapedPath = EscapePathSegments(FilePath.Trim());
        return $"https://api.github.com/repos/{Uri.EscapeDataString(Owner.Trim())}/{Uri.EscapeDataString(Repository.Trim())}/contents/{escapedPath}?ref={Uri.EscapeDataString(branch)}";
    }

    public string BuildBlobAttributionUrl(string? revision = null)
    {
        var refOrSha = string.IsNullOrWhiteSpace(revision)
            ? (string.IsNullOrWhiteSpace(BranchOrRef) ? "main" : BranchOrRef.Trim())
            : revision.Trim();
        var escapedPath = EscapePathSegments(FilePath.Trim());
        return $"https://github.com/{Uri.EscapeDataString(Owner.Trim())}/{Uri.EscapeDataString(Repository.Trim())}/blob/{Uri.EscapeDataString(refOrSha)}/{escapedPath}";
    }

    private static string InferFormatFromPath(string path)
    {
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return "json";
        if (path.EndsWith(".toml", StringComparison.OrdinalIgnoreCase)) return "toml";
        return string.Empty;
    }

    private static bool IsSafeFieldPath(string path)
    {
        var trimmed = path.Trim();
        if (!FieldPathRegex.IsMatch(trimmed) || trimmed.StartsWith('.') || trimmed.EndsWith('.') || trimmed.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        return trimmed.Split('.').Length <= 5;
    }

    private static string EscapePathSegments(string path) =>
        string.Join('/', path.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));
}
