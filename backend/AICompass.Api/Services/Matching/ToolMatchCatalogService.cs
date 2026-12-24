using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;

namespace AICompass.Api.Services.Matching;

public sealed class ToolMatchCatalogService(
    AICompassDbContext dbContext,
    IToolMatcherService matcherService) : IToolMatchCatalogService
{
    public async Task<ToolMatchResponse> FindMatchesAsync(
        string query,
        CancellationToken cancellationToken)
    {
        var candidates = await dbContext.AiTools
            .AsNoTracking()
            .Where(tool =>
                tool.VerificationStatus == VerificationStatus.Verified &&
                tool.ApprovalStatus == ApprovalStatus.Approved &&
                tool.IsPublished)
            .Select(tool => new ToolMatchCandidate(
                tool.Id,
                tool.Name,
                tool.Slug,
                tool.ShortDescription,
                tool.Description,
                tool.OfficialUrl,
                tool.LogoUrl,
                tool.Category != null && tool.Category.IsActive
                    ? new PublicCategoryDto(
                        tool.Category.Id,
                        tool.Category.Name,
                        tool.Category.Slug,
                        tool.Category.Description)
                    : null,
                tool.ToolUseCases
                    .Select(tu => new ToolMatchUseCaseInfo(
                        tu.UseCase.Name,
                        tu.UseCase.Slug,
                        tu.UseCase.Description))
                    .ToList(),
                tool.PublishedAt,
                tool.CreatedAt))
            .ToListAsync(cancellationToken);

        return matcherService.Match(query, candidates);
    }
}
