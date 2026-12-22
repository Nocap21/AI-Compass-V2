using System.ComponentModel.DataAnnotations;

namespace AICompass.Api.Contracts;

public sealed class ToolListQuery
{
    [Range(1, 1_000_000)]
    public int Page { get; init; } = 1;

    [Range(1, 100)]
    public int PageSize { get; init; } = 20;

    [StringLength(100)]
    public string? Search { get; init; }

    [Range(1, int.MaxValue)]
    public int? CategoryId { get; init; }

    public string SortBy { get; init; } = "name";

    public string SortDirection { get; init; } = "asc";
}
