using System.ComponentModel.DataAnnotations;
using AICompass.Api.Models.Enums;

namespace AICompass.Api.Contracts;

public sealed class AdminToolListQuery
{
    [Range(1, 1_000_000)] public int Page { get; init; } = 1;
    [Range(1, 100)] public int PageSize { get; init; } = 20;
    [StringLength(100)] public string? Search { get; init; }
    public VerificationStatus? VerificationStatus { get; init; }
    public ApprovalStatus? ApprovalStatus { get; init; }
    public bool? IsPublished { get; init; }
    public AcquisitionMethod? AcquisitionMethod { get; init; }
    [Range(1, int.MaxValue)] public int? SourceId { get; init; }
    [StringLength(32)] public string SortBy { get; init; } = "name";
    [StringLength(8)] public string SortDirection { get; init; } = "asc";
}

public sealed class AdminAiToolRequest
{
    [Required, StringLength(200, MinimumLength = 1)] public string Name { get; init; } = string.Empty;
    [Required, StringLength(500, MinimumLength = 1)] public string ShortDescription { get; init; } = string.Empty;
    [StringLength(4000)] public string? Description { get; init; }
    [Required, StringLength(2048, MinimumLength = 1)] public string OfficialUrl { get; init; } = string.Empty;
    [StringLength(2048)] public string? LogoUrl { get; init; }
    [Range(1, int.MaxValue)] public int? CategoryId { get; init; }
}

public sealed record AdminAiToolDto(
    int Id,
    string Name,
    string Slug,
    string ShortDescription,
    string? Description,
    string OfficialUrl,
    string? LogoUrl,
    PublicCategoryDto? Category,
    string VerificationStatus,
    string ApprovalStatus,
    bool IsPublished,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    string AcquisitionMethod = "Manual",
    string? ExternalReferenceId = null,
    string? SourceUrl = null,
    AdminToolSourceDto? Source = null,
    DateTimeOffset? PublishedAt = null);

public sealed record AdminToolSourceDto(int Id, string Name, string SourceType, string BaseUrl);

public sealed record AdminToolAcquisitionProvenanceDto(
    Guid JobId,
    string RawUrl,
    DateTimeOffset? ProcessedAt,
    string? Message);

public sealed record AdminAiToolDetailDto(
    int Id,
    string Name,
    string Slug,
    string ShortDescription,
    string? Description,
    string OfficialUrl,
    string? LogoUrl,
    PublicCategoryDto? Category,
    string VerificationStatus,
    string ApprovalStatus,
    bool IsPublished,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt,
    string AcquisitionMethod = "Manual",
    string? ExternalReferenceId = null,
    string? SourceUrl = null,
    AdminToolSourceDto? Source = null,
    DateTimeOffset? PublishedAt = null,
    string? NormalizedOfficialUrl = null,
    AdminToolAcquisitionProvenanceDto? AcquisitionProvenance = null);

public sealed class AdminCategoryListQuery
{
    [StringLength(100)] public string? Search { get; init; }
}

public sealed class AdminCategoryRequest
{
    [Required, StringLength(120, MinimumLength = 1)] public string Name { get; init; } = string.Empty;
    [StringLength(2000)] public string? Description { get; init; }
}

public sealed record AdminCategoryDto(
    int Id,
    string Name,
    string Slug,
    string? Description,
    bool IsActive,
    int ToolCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);
