using AICompass.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AICompass.Api.Services.Acquisition;

public interface IToolDuplicateDetector
{
    Task<DuplicateCheckResult> CheckDuplicateAsync(
        AICompassDbContext dbContext,
        string normalizedOfficialUrl,
        int? sourceId,
        string? externalReferenceId,
        CancellationToken cancellationToken);

    bool IsDuplicateConstraintViolation(DbUpdateException exception);
}

public sealed class ToolDuplicateDetector : IToolDuplicateDetector
{
    public async Task<DuplicateCheckResult> CheckDuplicateAsync(
        AICompassDbContext dbContext,
        string normalizedOfficialUrl,
        int? sourceId,
        string? externalReferenceId,
        CancellationToken cancellationToken)
    {
        if (sourceId.HasValue && !string.IsNullOrWhiteSpace(externalReferenceId))
        {
            var existingByRef = await dbContext.AiTools
                .AsNoTracking()
                .Where(tool => tool.SourceId == sourceId.Value && tool.ExternalReferenceId == externalReferenceId)
                .Select(tool => (int?)tool.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (existingByRef.HasValue)
            {
                return new DuplicateCheckResult(true, existingByRef.Value, "Matching SourceId and ExternalReferenceId.");
            }
        }

        var existingByUrl = await dbContext.AiTools
            .AsNoTracking()
            .Where(tool => tool.NormalizedOfficialUrl == normalizedOfficialUrl || tool.OfficialUrl == normalizedOfficialUrl)
            .Select(tool => (int?)tool.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (existingByUrl.HasValue)
        {
            return new DuplicateCheckResult(true, existingByUrl.Value, "Matching normalized official URL.");
        }

        return new DuplicateCheckResult(false, null, null);
    }

    public bool IsDuplicateConstraintViolation(DbUpdateException exception) =>
        SlugHelper.IsUniqueConstraintCollision(exception, "UX_AiTools_NormalizedOfficialUrl") ||
        SlugHelper.IsUniqueConstraintCollision(exception, "UX_AiTools_Source_ExternalReferenceId");
}
