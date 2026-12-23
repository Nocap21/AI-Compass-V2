using AICompass.Api.Models.Enums;

namespace AICompass.Api.Models;

public sealed class AiTool
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public string ShortDescription { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>
    /// Application validation should require an absolute HTTP or HTTPS URL.
    /// </summary>
    public string OfficialUrl { get; set; } = string.Empty;

    /// <summary>
    /// Canonicalized OfficialUrl populated for automated acquisitions to enforce DB-level deduplication.
    /// Null for manually created tools.
    /// </summary>
    public string? NormalizedOfficialUrl { get; set; }

    /// <summary>
    /// When supplied, application validation should require an absolute HTTP or HTTPS URL.
    /// </summary>
    public string? LogoUrl { get; set; }

    public int? CategoryId { get; set; }

    public Category? Category { get; set; }

    public int? SourceId { get; set; }

    public ToolSource? Source { get; set; }

    public string? ExternalReferenceId { get; set; }

    /// <summary>
    /// When supplied, application validation should require an absolute HTTP or HTTPS URL.
    /// </summary>
    public string? SourceUrl { get; set; }

    public AcquisitionMethod AcquisitionMethod { get; set; } = AcquisitionMethod.Manual;

    public VerificationStatus VerificationStatus { get; set; } = VerificationStatus.Pending;

    public ApprovalStatus ApprovalStatus { get; set; } = ApprovalStatus.Pending;

    public bool IsPublished { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? UpdatedAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public ICollection<ToolUseCase> ToolUseCases { get; set; } = [];
}
