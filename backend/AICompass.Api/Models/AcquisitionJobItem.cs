using AICompass.Api.Models.Enums;

namespace AICompass.Api.Models;

public sealed class AcquisitionJobItem
{
    public long Id { get; set; }

    public Guid AcquisitionJobId { get; set; }

    public AcquisitionJob AcquisitionJob { get; set; } = null!;

    public string RawUrl { get; set; } = string.Empty;

    public string? NormalizedUrl { get; set; }

    public string? ExternalReferenceId { get; set; }

    public AcquisitionItemOutcome Outcome { get; set; }

    public int? AiToolId { get; set; }

    public AiTool? AiTool { get; set; }

    public int? HttpStatusCode { get; set; }

    public string? ErrorCode { get; set; }

    public string? Message { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? ProcessedAt { get; set; }
}
