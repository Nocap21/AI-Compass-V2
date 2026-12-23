using System.Text;
using System.Text.Json;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.Extensions.Options;

namespace AICompass.Api.Services.Acquisition.Adapters;

public sealed class GitHubDatasetSourceAdapter(
    ISafeHttpFetcher httpFetcher,
    IOptions<AcquisitionOptions> options) : IAcquisitionSourceAdapter
{
    private static readonly JsonSerializerOptions ConfigSerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly string[] AllowedRawMediaTypes =
    [
        "application/json",
        "text/plain",
        "application/toml",
        "text/x-toml",
    ];

    private static readonly string[] AllowedApiMediaTypes =
    [
        "application/json",
        "application/vnd.github+json",
        "application/vnd.github.v3+json",
    ];

    public AcquisitionJobType JobType => AcquisitionJobType.GitHubDataset;

    public async Task<SourceDiscoveryResult> DiscoverAsync(
        AcquisitionJob job,
        ToolSource? source,
        CancellationToken cancellationToken)
    {
        if (source is null || string.IsNullOrWhiteSpace(source.ConfigurationJson))
        {
            return new SourceDiscoveryResult(false, [], "MISSING_GITHUB_CONFIG", "GitHub dataset configuration is missing.", false);
        }

        GitHubDatasetConfig? config;
        try
        {
            config = JsonSerializer.Deserialize<GitHubDatasetConfig>(source.ConfigurationJson, ConfigSerializerOptions);
        }
        catch (JsonException)
        {
            return new SourceDiscoveryResult(false, [], "INVALID_GITHUB_CONFIG", "GitHub dataset configuration JSON is invalid.", false);
        }

        string? validationError = null;
        if (config is null || !config.TryValidate(out validationError, out var format, out var retrievalMethod))
        {
            return new SourceDiscoveryResult(false, [], "INVALID_GITHUB_CONFIG", validationError ?? "GitHub dataset configuration is invalid.", false);
        }

        byte[] datasetBytes;
        string? revision = null;
        AcquisitionMethod method;

        if (retrievalMethod == "api")
        {
            method = AcquisitionMethod.ExternalApi;
            var apiUrl = config.BuildApiContentsUrl();
            var apiResult = await httpFetcher.FetchAsync(
                apiUrl,
                new SafeHttpFetchRequestOptions(
                    AllowedApiMediaTypes,
                    options.Value.MaxFeedOrDatasetResponseBytes,
                    "application/vnd.github+json",
                    options.Value.GitHubApiToken),
                cancellationToken);

            if (!apiResult.Succeeded)
            {
                return new SourceDiscoveryResult(false, [], apiResult.ErrorCode, apiResult.ErrorMessage, apiResult.IsTransientFailure);
            }

            if (!TryExtractFromGitHubContentsApi(apiResult.Content, out datasetBytes, out revision))
            {
                return new SourceDiscoveryResult(false, [], "INVALID_GITHUB_API_RESPONSE", "GitHub REST API response did not contain a valid base64-encoded file.", false);
            }
        }
        else
        {
            method = AcquisitionMethod.AutomatedDiscovery;
            var rawUrl = config.BuildRawUrl();
            var rawResult = await httpFetcher.FetchAsync(
                rawUrl,
                new SafeHttpFetchRequestOptions(
                    AllowedRawMediaTypes,
                    options.Value.MaxFeedOrDatasetResponseBytes,
                    "application/json, text/plain, application/toml"),
                cancellationToken);

            if (!rawResult.Succeeded)
            {
                return new SourceDiscoveryResult(false, [], rawResult.ErrorCode, rawResult.ErrorMessage, rawResult.IsTransientFailure);
            }

            datasetBytes = rawResult.Content;
        }

        var attributionUrl = config.BuildBlobAttributionUrl(revision);
        var parseResult = GitHubDatasetParser.Parse(
            datasetBytes,
            format,
            config,
            attributionUrl,
            revision,
            method,
            options.Value.MaxUrlsPerJob);

        if (!parseResult.Succeeded)
        {
            return new SourceDiscoveryResult(false, [], parseResult.ErrorCode, parseResult.ErrorMessage, false);
        }

        return new SourceDiscoveryResult(true, parseResult.Candidates, null, null, false);
    }

    private static bool TryExtractFromGitHubContentsApi(byte[] jsonBytes, out byte[] decodedContent, out string? sha)
    {
        decodedContent = [];
        sha = null;

        try
        {
            using var doc = JsonDocument.Parse(jsonBytes);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (root.TryGetProperty("sha", out var shaProp) && shaProp.ValueKind == JsonValueKind.String)
            {
                sha = shaProp.GetString();
            }

            if (!root.TryGetProperty("encoding", out var encProp) ||
                encProp.GetString() != "base64" ||
                !root.TryGetProperty("content", out var contentProp) ||
                contentProp.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var base64 = contentProp.GetString()?.Replace("\n", string.Empty).Replace("\r", string.Empty);
            if (string.IsNullOrWhiteSpace(base64))
            {
                return false;
            }

            decodedContent = Convert.FromBase64String(base64);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
