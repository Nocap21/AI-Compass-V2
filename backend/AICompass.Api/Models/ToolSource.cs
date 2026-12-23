using AICompass.Api.Models.Enums;

namespace AICompass.Api.Models;

public sealed class ToolSource
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public ToolSourceType SourceType { get; set; }

    /// <summary>
    /// The source URL. Application validation should require an absolute HTTP or HTTPS URL.
    /// </summary>
    public string BaseUrl { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public bool IsScheduled { get; set; }

    public int? ScheduleIntervalMinutes { get; set; }

    public DateTimeOffset? NextRunAt { get; set; }

    public string? AdapterKey { get; set; }

    public string? ConfigurationJson { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? LastCheckedAt { get; set; }

    public DateTimeOffset? LastSuccessAt { get; set; }

    public int ConsecutiveFailures { get; set; }

    public string? LastErrorSummary { get; set; }

    public ICollection<AiTool> AiTools { get; } = new List<AiTool>();

    public ICollection<AcquisitionJob> AcquisitionJobs { get; } = new List<AcquisitionJob>();
}
