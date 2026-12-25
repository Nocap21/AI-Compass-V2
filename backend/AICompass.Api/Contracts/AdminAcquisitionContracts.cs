using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using AICompass.Api.Models.Enums;

namespace AICompass.Api.Contracts;

public sealed class AdminAcquisitionSourceRequest
{
    [Required, StringLength(200, MinimumLength = 1)]
    public string Name { get; init; } = string.Empty;

    [Required]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ToolSourceType SourceType { get; init; }

    [Required, StringLength(2048, MinimumLength = 1)]
    public string BaseUrl { get; init; } = string.Empty;

    public bool IsActive { get; init; } = true;

    public bool IsScheduled { get; init; }

    [Range(1, 525_600)]
    public int? ScheduleIntervalMinutes { get; init; }

    [StringLength(64)]
    public string? AdapterKey { get; init; }

    [StringLength(16_384)]
    public string? ConfigurationJson { get; init; }
}

public sealed record AdminAcquisitionSourceDto(
    int Id,
    string Name,
    string SourceType,
    string BaseUrl,
    bool IsActive,
    bool IsScheduled,
    int? ScheduleIntervalMinutes,
    DateTimeOffset? NextRunAt,
    string? AdapterKey,
    string? ConfigurationJson,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastCheckedAt,
    DateTimeOffset? LastSuccessAt,
    int ConsecutiveFailures,
    string? LastErrorSummary);

public sealed class AdminBulkUrlSubmitRequest
{
    [Required, MinLength(1)]
    public IReadOnlyList<string> Urls { get; init; } = [];
}

public sealed class AdminAcquisitionJobListQuery
{
    [Range(1, 1_000_000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 20;

    public AcquisitionJobStatus? Status { get; init; }

    public AcquisitionJobType? JobType { get; init; }

    [Range(1, int.MaxValue)]
    public int? SourceId { get; init; }
}

public sealed record AdminAcquisitionJobDto(
    Guid Id,
    int? SourceId,
    string? SourceName,
    string JobType,
    string TriggerType,
    string Status,
    int AttemptCount,
    int DiscoveredCount,
    int ProcessedCount,
    int CreatedCount,
    int DuplicateCount,
    int InvalidCount,
    int FailedCount,
    bool CancellationRequested,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt,
    string? LastErrorSummary);

public sealed record AdminAcquisitionJobItemDto(
    long Id,
    string RawUrl,
    string? NormalizedUrl,
    string? ExternalReferenceId,
    string Outcome,
    int? AiToolId,
    int? HttpStatusCode,
    string? ErrorCode,
    string? Message,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ProcessedAt);

public sealed record AdminAcquisitionJobDetailDto(
    AdminAcquisitionJobDto Job,
    IReadOnlyList<AdminAcquisitionJobItemDto> Items,
    int TotalItemCount = 0,
    bool ItemsTruncated = false);
