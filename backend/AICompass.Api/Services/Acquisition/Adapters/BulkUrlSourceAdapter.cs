using System.Text.Json;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.Extensions.Options;

namespace AICompass.Api.Services.Acquisition.Adapters;

public sealed record BulkUrlsJobPayload(IReadOnlyList<string> Urls);

public sealed class BulkUrlSourceAdapter(IOptions<AcquisitionOptions> options) : IAcquisitionSourceAdapter
{
    public AcquisitionJobType JobType => AcquisitionJobType.BulkUrls;

    public Task<SourceDiscoveryResult> DiscoverAsync(
        AcquisitionJob job,
        ToolSource? source,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(job.PayloadJson))
        {
            return Task.FromResult(new SourceDiscoveryResult(
                false, [], "EMPTY_PAYLOAD", "Bulk URL job payload is missing.", false));
        }

        BulkUrlsJobPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<BulkUrlsJobPayload>(job.PayloadJson);
        }
        catch (JsonException)
        {
            return Task.FromResult(new SourceDiscoveryResult(
                false, [], "INVALID_PAYLOAD", "Bulk URL job payload is invalid.", false));
        }

        if (payload?.Urls is null || payload.Urls.Count == 0)
        {
            return Task.FromResult(new SourceDiscoveryResult(
                false, [], "EMPTY_PAYLOAD", "No URLs were provided in the bulk URL job.", false));
        }

        var maxUrls = Math.Max(1, options.Value.MaxUrlsPerJob);
        var seeds = payload.Urls
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Take(maxUrls)
            .Select(u => new AcquisitionCandidateSeed(
                u.Trim(),
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                [],
                null,
                [],
                AcquisitionMethod.AutomatedDiscovery,
                RequiresHtmlFetch: true))
            .ToArray();

        return Task.FromResult(new SourceDiscoveryResult(true, seeds, null, null, false));
    }
}
