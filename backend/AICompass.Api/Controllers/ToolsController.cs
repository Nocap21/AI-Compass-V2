using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using AICompass.Api.Services.Matching;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace AICompass.Api.Controllers;

[ApiController]
[Route("api/tools")]
public sealed class ToolsController(
    AICompassDbContext dbContext,
    IToolMatchCatalogService toolMatchCatalogService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResponse<PublicAiToolListItemDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResponse<PublicAiToolListItemDto>>> GetAll(
        [FromQuery] ToolListQuery query,
        CancellationToken cancellationToken)
    {
        var sortBy = query.SortBy.Trim();
        var sortDirection = query.SortDirection.Trim();
        if (!IsAllowedSortBy(sortBy))
        {
            ModelState.AddModelError(nameof(query.SortBy), "Sort by must be 'name' or 'createdAt'.");
        }

        if (!IsAllowedSortDirection(sortDirection))
        {
            ModelState.AddModelError(nameof(query.SortDirection), "Sort direction must be 'asc' or 'desc'.");
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var tools = GetPublicTools();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            tools = tools.Where(tool =>
                tool.Name.Contains(search) ||
                tool.ShortDescription.Contains(search) ||
                (tool.Description != null && tool.Description.Contains(search)));
        }

        if (query.CategoryId is int categoryId)
        {
            tools = tools.Where(tool =>
                tool.CategoryId == categoryId &&
                tool.Category != null &&
                tool.Category.IsActive);
        }

        var totalCount = await tools.CountAsync(cancellationToken);
        var descending = sortDirection.Equals("desc", StringComparison.OrdinalIgnoreCase);
        var orderedTools = OrderTools(tools, sortBy, descending);
        var items = await orderedTools
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(tool => new PublicAiToolListItemDto(
                tool.Id,
                tool.Name,
                tool.Slug,
                tool.ShortDescription,
                tool.OfficialUrl,
                tool.LogoUrl,
                tool.Category != null && tool.Category.IsActive
                    ? new PublicCategoryDto(
                        tool.Category.Id,
                        tool.Category.Name,
                        tool.Category.Slug,
                        tool.Category.Description)
                    : null,
                tool.CreatedAt))
            .ToListAsync(cancellationToken);

        var totalPages = (int)Math.Ceiling(totalCount / (double)query.PageSize);
        return Ok(new PagedResponse<PublicAiToolListItemDto>(
            items,
            query.Page,
            query.PageSize,
            totalCount,
            totalPages));
    }

    [HttpGet("{slug}")]
    [ProducesResponseType<PublicAiToolDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PublicAiToolDetailDto>> GetBySlug(
        string slug,
        CancellationToken cancellationToken)
    {
        var normalizedSlug = slug.Trim();
        var tool = await GetPublicTools()
            .Where(item => item.Slug == normalizedSlug)
            .Select(item => new PublicAiToolDetailDto(
                item.Id,
                item.Name,
                item.Slug,
                item.ShortDescription,
                item.Description,
                item.OfficialUrl,
                item.LogoUrl,
                item.Category != null && item.Category.IsActive
                    ? new PublicCategoryDto(
                        item.Category.Id,
                        item.Category.Name,
                        item.Category.Slug,
                        item.Category.Description)
                    : null))
            .SingleOrDefaultAsync(cancellationToken);

        return tool is null
            ? Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "AI tool not found",
                detail: "The requested public AI tool was not found.")
            : Ok(tool);
    }

    [AllowAnonymous]
    [EnableRateLimiting("ToolMatchAttempts")]
    [HttpPost("match")]
    [ProducesResponseType<ToolMatchResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ToolMatchResponse>> Match(
        ToolMatchRequest request,
        CancellationToken cancellationToken)
    {
        var trimmedQuery = request.Query?.Trim() ?? string.Empty;
        if (trimmedQuery.Length < 3)
        {
            ModelState.AddModelError(
                nameof(request.Query),
                "Describe what you need in at least 3 characters.");
        }
        else if (trimmedQuery.Length > 500)
        {
            ModelState.AddModelError(
                nameof(request.Query),
                "Description cannot exceed 500 characters.");
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var response = await toolMatchCatalogService.FindMatchesAsync(trimmedQuery, cancellationToken);
        return Ok(response);
    }

    private IQueryable<AiTool> GetPublicTools() => dbContext.AiTools
        .AsNoTracking()
        .Where(tool =>
            tool.VerificationStatus == VerificationStatus.Verified &&
            tool.ApprovalStatus == ApprovalStatus.Approved &&
            tool.IsPublished);

    private static IOrderedQueryable<AiTool> OrderTools(
        IQueryable<AiTool> tools,
        string sortBy,
        bool descending)
    {
        return (sortBy.ToLowerInvariant(), descending) switch
        {
            ("name", false) => tools.OrderBy(tool => tool.Name).ThenBy(tool => tool.Id),
            ("name", true) => tools.OrderByDescending(tool => tool.Name).ThenBy(tool => tool.Id),
            ("createdat", false) => tools.OrderBy(tool => tool.CreatedAt).ThenBy(tool => tool.Id),
            ("createdat", true) => tools.OrderByDescending(tool => tool.CreatedAt).ThenBy(tool => tool.Id),
            _ => throw new InvalidOperationException("Sort options must be validated before ordering."),
        };
    }

    private static bool IsAllowedSortBy(string value) =>
        value.Equals("name", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("createdAt", StringComparison.OrdinalIgnoreCase);

    private static bool IsAllowedSortDirection(string value) =>
        value.Equals("asc", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("desc", StringComparison.OrdinalIgnoreCase);
}
