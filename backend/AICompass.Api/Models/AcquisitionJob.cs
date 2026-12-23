using AICompass.Api.Models.Enums;

namespace AICompass.Api.Models;

public sealed class AcquisitionJob
{
    public Guid Id { get; set; }

    public int? SourceId { get; set; }

    public ToolSource? Source { get; set; }

    public AcquisitionJobType JobType { get; set; }

    public AcquisitionTriggerType TriggerType { get; set; }

    public AcquisitionJobStatus Status { get; set; }

    public Guid? ClaimId { get; set; }

    public DateTimeOffset? ProcessingStartedAt { get; set; }

    public int AttemptCount { get; set; }

    public DateTimeOffset NextAttemptAt { get; set; }

    public string? PayloadJson { get; set; }

    public int DiscoveredCount { get; set; }

    public int ProcessedCount { get; set; }

    public int CreatedCount { get; set; }

    public int DuplicateCount { get; set; }

    public int InvalidCount { get; set; }

    public int FailedCount { get; set; }

    public string? CreatedByUserId { get; set; }

    public ApplicationUser? CreatedByUser { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public string? LastErrorSummary { get; set; }

    public bool CancellationRequested { get; set; }

    public ICollection<AcquisitionJobItem> Items { get; } = new List<AcquisitionJobItem>();
}
