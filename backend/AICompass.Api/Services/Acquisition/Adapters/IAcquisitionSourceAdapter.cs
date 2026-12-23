using AICompass.Api.Models;
using AICompass.Api.Models.Enums;

namespace AICompass.Api.Services.Acquisition.Adapters;

public sealed record SourceDiscoveryResult(
    bool Succeeded,
    IReadOnlyList<AcquisitionCandidateSeed> Candidates,
    string? ErrorCode,
    string? ErrorMessage,
    bool IsTransientFailure);

public interface IAcquisitionSourceAdapter
{
    AcquisitionJobType JobType { get; }

    Task<SourceDiscoveryResult> DiscoverAsync(
        AcquisitionJob job,
        ToolSource? source,
        CancellationToken cancellationToken);
}
