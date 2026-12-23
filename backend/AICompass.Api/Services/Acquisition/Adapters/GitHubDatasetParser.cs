using System.Text;
using System.Text.Json;
using AICompass.Api.Models.Enums;
using Tomlyn;
using Tomlyn.Model;

namespace AICompass.Api.Services.Acquisition.Adapters;

public sealed record GitHubDatasetParseResult(
    bool Succeeded,
    IReadOnlyList<AcquisitionCandidateSeed> Candidates,
    string? ErrorCode,
    string? ErrorMessage);

public static class GitHubDatasetParser
{
    public static GitHubDatasetParseResult Parse(
        byte[] content,
        string format,
        GitHubDatasetConfig config,
        string attributionUrl,
        string? revision,
        AcquisitionMethod acquisitionMethod,
        int maxItems)
    {
        var text = Encoding.UTF8.GetString(content);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new GitHubDatasetParseResult(false, [], "EMPTY_DATASET", "Dataset content is empty.");
        }

        return format.ToLowerInvariant() switch
        {
            "json" => ParseJson(text, config, attributionUrl, revision, acquisitionMethod, maxItems),
            "toml" => ParseToml(text, config, attributionUrl, revision, acquisitionMethod, maxItems),
            _ => new GitHubDatasetParseResult(false, [], "UNSUPPORTED_FORMAT", "Unsupported dataset format."),
        };
    }

    private static GitHubDatasetParseResult ParseJson(
        string text,
        GitHubDatasetConfig config,
        string attributionUrl,
        string? revision,
        AcquisitionMethod acquisitionMethod,
        int maxItems)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 32 });
        }
        catch (JsonException)
        {
            return new GitHubDatasetParseResult(false, [], "INVALID_JSON", "GitHub dataset is not valid JSON.");
        }

        using (document)
        {
            var target = document.RootElement;
            if (!string.IsNullOrWhiteSpace(config.ItemsPath))
            {
                if (!TryNavigateJson(target, config.ItemsPath, out target))
                {
                    return new GitHubDatasetParseResult(false, [], "INVALID_ITEMS_PATH", "Configured ItemsPath was not found in the JSON dataset.");
                }
            }
            else if (target.ValueKind == JsonValueKind.Object)
            {
                if (TryGetPropertyIgnoreCase(target, "tools", out var toolsProp) && toolsProp.ValueKind == JsonValueKind.Array)
                {
                    target = toolsProp;
                }
                else if (TryGetPropertyIgnoreCase(target, "items", out var itemsProp) && itemsProp.ValueKind == JsonValueKind.Array)
                {
                    target = itemsProp;
                }
            }

            if (target.ValueKind != JsonValueKind.Array)
            {
                return new GitHubDatasetParseResult(false, [], "INVALID_DATASET_STRUCTURE", "JSON dataset root or ItemsPath must resolve to an array of tool entries.");
            }

            var seeds = new List<AcquisitionCandidateSeed>();
            var index = 0;
            foreach (var element in target.EnumerateArray())
            {
                if (seeds.Count >= maxItems) break;
                if (element.ValueKind != JsonValueKind.Object)
                {
                    index++;
                    continue;
                }

                var seed = MapJsonElement(element, config, attributionUrl, revision, acquisitionMethod, index);
                seeds.Add(seed);
                index++;
            }

            return new GitHubDatasetParseResult(true, seeds, null, null);
        }
    }

    private static GitHubDatasetParseResult ParseToml(
        string text,
        GitHubDatasetConfig config,
        string attributionUrl,
        string? revision,
        AcquisitionMethod acquisitionMethod,
        int maxItems)
    {
        TomlTable rootTable;
        try
        {
            rootTable = TomlSerializer.Deserialize<TomlTable>(text) ?? new TomlTable();
        }
        catch (Exception)
        {
            return new GitHubDatasetParseResult(false, [], "INVALID_TOML", "GitHub dataset is not valid TOML.");
        }

        object? target = rootTable;
        if (!string.IsNullOrWhiteSpace(config.ItemsPath))
        {
            if (!TryNavigateToml(rootTable, config.ItemsPath, out target))
            {
                return new GitHubDatasetParseResult(false, [], "INVALID_ITEMS_PATH", "Configured ItemsPath was not found in the TOML dataset.");
            }
        }
        else
        {
            if (TryGetTomlValueIgnoreCase(rootTable, "tools", out var toolsVal) && toolsVal is TomlTableArray or TomlArray)
            {
                target = toolsVal;
            }
            else if (TryGetTomlValueIgnoreCase(rootTable, "items", out var itemsVal) && itemsVal is TomlTableArray or TomlArray)
            {
                target = itemsVal;
            }
        }

        IEnumerable<TomlTable> tables;
        if (target is TomlTableArray tableArray)
        {
            tables = tableArray;
        }
        else if (target is TomlArray array)
        {
            tables = array.OfType<TomlTable>();
        }
        else
        {
            return new GitHubDatasetParseResult(false, [], "INVALID_DATASET_STRUCTURE", "TOML dataset must contain an array of tables (e.g. [[tools]] or ItemsPath).");
        }

        var seeds = new List<AcquisitionCandidateSeed>();
        var index = 0;
        foreach (var table in tables)
        {
            if (seeds.Count >= maxItems) break;
            seeds.Add(MapTomlTable(table, config, attributionUrl, revision, acquisitionMethod, index));
            index++;
        }

        return new GitHubDatasetParseResult(true, seeds, null, null);
    }

    private static AcquisitionCandidateSeed MapJsonElement(
        JsonElement element,
        GitHubDatasetConfig config,
        string attributionUrl,
        string? revision,
        AcquisitionMethod acquisitionMethod,
        int index)
    {
        var map = config.FieldMapping;
        var officialUrl = ReadJsonString(element, map?.OfficialUrl, "officialUrl", "url", "website", "homepage") ?? string.Empty;
        var name = ReadJsonString(element, map?.Name, "name", "title");
        var shortDesc = ReadJsonString(element, map?.ShortDescription, "shortDescription", "summary", "tagline");
        var desc = ReadJsonString(element, map?.Description, "description", "details");
        var logoUrl = ReadJsonString(element, map?.LogoUrl, "logoUrl", "logo", "icon");
        var category = ReadJsonString(element, map?.Category, "category");
        var pricing = ReadJsonString(element, map?.Pricing, "pricing", "pricingModel");
        var sourceUrl = ReadJsonString(element, map?.SourceUrl, "sourceUrl") ?? attributionUrl;
        var extId = ReadJsonString(element, map?.ExternalReferenceId, "externalReferenceId", "id", "slug")
                    ?? BuildFallbackExternalRef(config, revision, index);
        var tags = ReadJsonStringList(element, map?.Tags, "tags", "keywords");

        return new AcquisitionCandidateSeed(
            officialUrl,
            sourceUrl,
            extId,
            name,
            shortDesc,
            desc,
            logoUrl,
            category,
            tags,
            pricing,
            [],
            acquisitionMethod,
            RequiresHtmlFetch: config.EnrichFromHtml);
    }

    private static AcquisitionCandidateSeed MapTomlTable(
        TomlTable table,
        GitHubDatasetConfig config,
        string attributionUrl,
        string? revision,
        AcquisitionMethod acquisitionMethod,
        int index)
    {
        var map = config.FieldMapping;
        var officialUrl = ReadTomlString(table, map?.OfficialUrl, "officialUrl", "url", "website", "homepage") ?? string.Empty;
        var name = ReadTomlString(table, map?.Name, "name", "title");
        var shortDesc = ReadTomlString(table, map?.ShortDescription, "shortDescription", "summary", "tagline");
        var desc = ReadTomlString(table, map?.Description, "description", "details");
        var logoUrl = ReadTomlString(table, map?.LogoUrl, "logoUrl", "logo", "icon");
        var category = ReadTomlString(table, map?.Category, "category");
        var pricing = ReadTomlString(table, map?.Pricing, "pricing", "pricingModel");
        var sourceUrl = ReadTomlString(table, map?.SourceUrl, "sourceUrl") ?? attributionUrl;
        var extId = ReadTomlString(table, map?.ExternalReferenceId, "externalReferenceId", "id", "slug")
                    ?? BuildFallbackExternalRef(config, revision, index);
        var tags = ReadTomlStringList(table, map?.Tags, "tags", "keywords");

        return new AcquisitionCandidateSeed(
            officialUrl,
            sourceUrl,
            extId,
            name,
            shortDesc,
            desc,
            logoUrl,
            category,
            tags,
            pricing,
            [],
            acquisitionMethod,
            RequiresHtmlFetch: config.EnrichFromHtml);
    }

    private static string BuildFallbackExternalRef(GitHubDatasetConfig config, string? revision, int index)
    {
        var refPart = string.IsNullOrWhiteSpace(revision) ? config.BranchOrRef : revision;
        return $"{config.Owner}/{config.Repository}@{refPart}:{config.FilePath}#{index}";
    }

    private static string? ReadJsonString(JsonElement root, string? configuredPath, params string[] defaults)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return TryNavigateJson(root, configuredPath, out var found) && found.ValueKind == JsonValueKind.String
                ? found.GetString()?.Trim()
                : null;
        }

        foreach (var key in defaults)
        {
            if (TryGetPropertyIgnoreCase(root, key, out var found) && found.ValueKind == JsonValueKind.String)
            {
                var value = found.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(value)) return value;
            }
        }

        return null;
    }

    private static IReadOnlyList<string> ReadJsonStringList(JsonElement root, string? configuredPath, params string[] defaults)
    {
        JsonElement target = default;
        var found = false;

        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            found = TryNavigateJson(root, configuredPath, out target);
        }
        else
        {
            foreach (var key in defaults)
            {
                if (TryGetPropertyIgnoreCase(root, key, out target))
                {
                    found = true;
                    break;
                }
            }
        }

        if (!found) return [];

        if (target.ValueKind == JsonValueKind.Array)
        {
            return target.EnumerateArray()
                .Where(e => e.ValueKind == JsonValueKind.String)
                .Select(e => e.GetString()?.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!)
                .Take(20)
                .ToArray();
        }

        if (target.ValueKind == JsonValueKind.String)
        {
            var str = target.GetString();
            if (!string.IsNullOrWhiteSpace(str))
            {
                return str.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Take(20)
                    .ToArray();
            }
        }

        return [];
    }

    private static bool TryNavigateJson(JsonElement root, string path, out JsonElement result)
    {
        result = root;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (result.ValueKind != JsonValueKind.Object || !TryGetPropertyIgnoreCase(result, segment, out result))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? ReadTomlString(TomlTable root, string? configuredPath, params string[] defaults)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            return TryNavigateToml(root, configuredPath, out var found) && found is string s
                ? s.Trim()
                : null;
        }

        foreach (var key in defaults)
        {
            if (TryGetTomlValueIgnoreCase(root, key, out var found) && found is string s && !string.IsNullOrWhiteSpace(s))
            {
                return s.Trim();
            }
        }

        return null;
    }

    private static IReadOnlyList<string> ReadTomlStringList(TomlTable root, string? configuredPath, params string[] defaults)
    {
        object? target = null;
        var found = false;

        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            found = TryNavigateToml(root, configuredPath, out target);
        }
        else
        {
            foreach (var key in defaults)
            {
                if (TryGetTomlValueIgnoreCase(root, key, out target))
                {
                    found = true;
                    break;
                }
            }
        }

        if (!found) return [];

        if (target is TomlArray array)
        {
            return array.OfType<string>()
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Take(20)
                .ToArray();
        }

        if (target is string str && !string.IsNullOrWhiteSpace(str))
        {
            return str.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Take(20)
                .ToArray();
        }

        return [];
    }

    private static bool TryNavigateToml(TomlTable root, string path, out object? result)
    {
        object? current = root;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (current is not TomlTable table || !TryGetTomlValueIgnoreCase(table, segment, out current))
            {
                result = null;
                return false;
            }
        }

        result = current;
        return true;
    }

    private static bool TryGetTomlValueIgnoreCase(TomlTable table, string key, out object? value)
    {
        foreach (var kvp in table)
        {
            if (kvp.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                value = kvp.Value;
                return true;
            }
        }

        value = null;
        return false;
    }
}
