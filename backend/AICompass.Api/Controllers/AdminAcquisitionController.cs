using System.Data;
using System.Security.Claims;
using System.Text.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using AICompass.Api.Services.Acquisition;
using AICompass.Api.Services.Acquisition.Adapters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;

namespace AICompass.Api.Controllers;

[ApiController]
[Route("api/admin/acquisition")]
[Authorize(Policy = ApplicationPolicies.Admin)]
public sealed class AdminAcquisitionController(
    AICompassDbContext dbContext,
    IUrlNormalizer urlNormalizer,
    IOptions<AcquisitionOptions> acquisitionOptions,
    TimeProvider timeProvider) : ControllerBase
{
    private static readonly JsonSerializerOptions ConfigSerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
    };

    [HttpGet("sources")]
    [ProducesResponseType<IReadOnlyList<AdminAcquisitionSourceDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AdminAcquisitionSourceDto>>> GetSources(
        CancellationToken cancellationToken)
    {
        var sources = await dbContext.ToolSources
            .AsNoTracking()
            .OrderBy(s => s.Name)
            .ThenBy(s => s.Id)
            .Select(s => ToSourceDto(s))
            .ToListAsync(cancellationToken);

        return Ok(sources);
    }

    [HttpPost("sources")]
    [ProducesResponseType<AdminAcquisitionSourceDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AdminAcquisitionSourceDto>> CreateSource(
        AdminAcquisitionSourceRequest request,
        CancellationToken cancellationToken)
    {
        if (!ValidateSourceRequest(request, out var normalizedBaseUrl))
        {
            return ValidationProblem(ModelState);
        }

        var now = timeProvider.GetUtcNow();
        var source = new ToolSource
        {
            Name = request.Name.Trim(),
            SourceType = request.SourceType,
            BaseUrl = normalizedBaseUrl,
            IsActive = request.IsActive,
            IsScheduled = request.IsScheduled,
            ScheduleIntervalMinutes = request.ScheduleIntervalMinutes,
            NextRunAt = request.IsScheduled && request.ScheduleIntervalMinutes.HasValue
                ? now
                : null,
            AdapterKey = string.IsNullOrWhiteSpace(request.AdapterKey) ? null : request.AdapterKey.Trim(),
            ConfigurationJson = string.IsNullOrWhiteSpace(request.ConfigurationJson) ? null : request.ConfigurationJson.Trim(),
            CreatedAt = now,
        };

        dbContext.ToolSources.Add(source);
        await dbContext.SaveChangesAsync(cancellationToken);

        var dto = ToSourceDto(source);
        return Created($"/api/admin/acquisition/sources/{source.Id}", dto);
    }

    [HttpPut("sources/{id:int}")]
    [ProducesResponseType<AdminAcquisitionSourceDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminAcquisitionSourceDto>> UpdateSource(
        int id,
        AdminAcquisitionSourceRequest request,
        CancellationToken cancellationToken)
    {
        if (!ValidateSourceRequest(request, out var normalizedBaseUrl))
        {
            return ValidationProblem(ModelState);
        }

        var source = await dbContext.ToolSources.SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (source is null)
        {
            return NotFound();
        }

        var now = timeProvider.GetUtcNow();
        var wasActive = source.IsActive;
        var wasScheduled = source.IsScheduled;
        var previousInterval = source.ScheduleIntervalMinutes;

        source.Name = request.Name.Trim();
        source.SourceType = request.SourceType;
        source.BaseUrl = normalizedBaseUrl;
        source.IsActive = request.IsActive;
        source.IsScheduled = request.IsScheduled;
        source.ScheduleIntervalMinutes = request.ScheduleIntervalMinutes;
        if (!request.IsActive || !request.IsScheduled || !request.ScheduleIntervalMinutes.HasValue)
        {
            source.NextRunAt = null;
        }
        else if (!wasActive || !wasScheduled || previousInterval != request.ScheduleIntervalMinutes)
        {
            source.NextRunAt = now.AddMinutes(request.ScheduleIntervalMinutes.Value);
        }

        source.AdapterKey = string.IsNullOrWhiteSpace(request.AdapterKey) ? null : request.AdapterKey.Trim();
        source.ConfigurationJson = string.IsNullOrWhiteSpace(request.ConfigurationJson) ? null : request.ConfigurationJson.Trim();

        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok(ToSourceDto(source));
    }

    [HttpPost("sources/{id:int}/run")]
    [ProducesResponseType<AdminAcquisitionJobDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminAcquisitionJobDto>> RunSource(
        int id,
        CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        try
        {
            if (!await AcquireSourceRunLockAsync(id, cancellationToken))
            {
                await RollbackSafelyAsync(transaction, CancellationToken.None);
                return Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Acquisition job already active",
                    Detail = "An acquisition job for this source is already being triggered. Please retry.",
                });
            }

            var source = await dbContext.ToolSources
                .AsNoTracking()
                .SingleOrDefaultAsync(s => s.Id == id, cancellationToken);

            if (source is null)
            {
                await RollbackSafelyAsync(transaction, CancellationToken.None);
                return NotFound();
            }

            if (!source.IsActive)
            {
                await RollbackSafelyAsync(transaction, CancellationToken.None);
                return Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Source is inactive",
                    Detail = "Activate the tool source before triggering an acquisition run.",
                });
            }

            var jobType = MapSourceTypeToJobType(source.SourceType);
            if (jobType is null)
            {
                await RollbackSafelyAsync(transaction, CancellationToken.None);
                return Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Unsupported source type",
                    Detail = "This source type is not supported by the automated acquisition pipeline.",
                });
            }

            var hasActiveJob = await dbContext.AcquisitionJobs.AnyAsync(
                j => j.SourceId == id && (j.Status == AcquisitionJobStatus.Pending || j.Status == AcquisitionJobStatus.Processing),
                cancellationToken);

            if (hasActiveJob)
            {
                await RollbackSafelyAsync(transaction, cancellationToken);
                return Conflict(new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
                    Title = "Acquisition job already active",
                    Detail = "An acquisition job for this source is already pending or processing.",
                });
            }

            var now = timeProvider.GetUtcNow();
            var job = new AcquisitionJob
            {
                Id = Guid.NewGuid(),
                SourceId = source.Id,
                JobType = jobType.Value,
                TriggerType = AcquisitionTriggerType.Manual,
                Status = AcquisitionJobStatus.Pending,
                NextAttemptAt = now,
                CreatedByUserId = GetCurrentUserId(),
                CreatedAt = now,
            };

            dbContext.AcquisitionJobs.Add(job);
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return AcceptedAtAction(nameof(GetJob), new { id = job.Id }, ToJobDto(job, source.Name));
        }
        catch (Exception exception) when (exception is SqlException { Number: 1205 } ||
                                          exception.InnerException is SqlException { Number: 1205 })
        {
            await RollbackSafelyAsync(transaction, CancellationToken.None);
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Acquisition job already active",
                Detail = "An acquisition job for this source was triggered concurrently. Please retry.",
            });
        }
    }

    [HttpPost("bulk-urls")]
    [ProducesResponseType<AdminAcquisitionJobDto>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AdminAcquisitionJobDto>> SubmitBulkUrls(
        AdminBulkUrlSubmitRequest request,
        CancellationToken cancellationToken)
    {
        var maxBulk = Math.Max(1, acquisitionOptions.Value.MaxBulkSubmitUrls);
        if (request.Urls.Count == 0)
        {
            ModelState.AddModelError(nameof(request.Urls), "At least one URL is required.");
            return ValidationProblem(ModelState);
        }

        if (request.Urls.Count > maxBulk)
        {
            ModelState.AddModelError(nameof(request.Urls), $"A maximum of {maxBulk} URLs can be submitted per batch.");
            return ValidationProblem(ModelState);
        }

        var normalizedUrls = new List<string>(request.Urls.Count);
        for (var i = 0; i < request.Urls.Count; i++)
        {
            var raw = request.Urls[i];
            if (!urlNormalizer.TryNormalizePublicHttpUrl(raw, out var normalized, out _))
            {
                ModelState.AddModelError($"{nameof(request.Urls)}[{i}]", "Enter a valid public HTTP or HTTPS URL without embedded credentials.");
            }
            else
            {
                normalizedUrls.Add(normalized);
            }
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var now = timeProvider.GetUtcNow();
        var job = new AcquisitionJob
        {
            Id = Guid.NewGuid(),
            JobType = AcquisitionJobType.BulkUrls,
            TriggerType = AcquisitionTriggerType.Manual,
            Status = AcquisitionJobStatus.Pending,
            NextAttemptAt = now,
            PayloadJson = JsonSerializer.Serialize(new BulkUrlsJobPayload(normalizedUrls)),
            CreatedByUserId = GetCurrentUserId(),
            CreatedAt = now,
        };

        dbContext.AcquisitionJobs.Add(job);
        await dbContext.SaveChangesAsync(cancellationToken);

        return AcceptedAtAction(nameof(GetJob), new { id = job.Id }, ToJobDto(job, null));
    }

    [HttpGet("jobs")]
    [ProducesResponseType<PagedResponse<AdminAcquisitionJobDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResponse<AdminAcquisitionJobDto>>> GetJobs(
        [FromQuery] AdminAcquisitionJobListQuery query,
        CancellationToken cancellationToken)
    {
        var jobs = dbContext.AcquisitionJobs.AsNoTracking().AsQueryable();

        if (query.Status is { } status)
            jobs = jobs.Where(j => j.Status == status);

        if (query.JobType is { } jobType)
            jobs = jobs.Where(j => j.JobType == jobType);

        if (query.SourceId is { } sourceId)
            jobs = jobs.Where(j => j.SourceId == sourceId);

        var totalCount = await jobs.CountAsync(cancellationToken);
        var items = await jobs
            .OrderByDescending(j => j.CreatedAt)
            .ThenBy(j => j.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(j => new AdminAcquisitionJobDto(
                j.Id,
                j.SourceId,
                j.Source != null ? j.Source.Name : null,
                j.JobType.ToString(),
                j.TriggerType.ToString(),
                j.Status.ToString(),
                j.AttemptCount,
                j.DiscoveredCount,
                j.ProcessedCount,
                j.CreatedCount,
                j.DuplicateCount,
                j.InvalidCount,
                j.FailedCount,
                j.CancellationRequested,
                j.CreatedAt,
                j.StartedAt,
                j.CompletedAt,
                j.LastErrorSummary))
            .ToListAsync(cancellationToken);

        var totalPages = (int)Math.Ceiling(totalCount / (double)query.PageSize);
        return Ok(new PagedResponse<AdminAcquisitionJobDto>(items, query.Page, query.PageSize, totalCount, totalPages));
    }

    [HttpGet("jobs/{id:guid}")]
    [ProducesResponseType<AdminAcquisitionJobDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminAcquisitionJobDetailDto>> GetJob(
        Guid id,
        CancellationToken cancellationToken)
    {
        var job = await dbContext.AcquisitionJobs
            .AsNoTracking()
            .Where(j => j.Id == id)
            .Select(j => new AdminAcquisitionJobDto(
                j.Id,
                j.SourceId,
                j.Source != null ? j.Source.Name : null,
                j.JobType.ToString(),
                j.TriggerType.ToString(),
                j.Status.ToString(),
                j.AttemptCount,
                j.DiscoveredCount,
                j.ProcessedCount,
                j.CreatedCount,
                j.DuplicateCount,
                j.InvalidCount,
                j.FailedCount,
                j.CancellationRequested,
                j.CreatedAt,
                j.StartedAt,
                j.CompletedAt,
                j.LastErrorSummary))
            .SingleOrDefaultAsync(cancellationToken);

        if (job is null)
        {
            return NotFound();
        }

        var totalItemCount = await dbContext.AcquisitionJobItems
            .AsNoTracking()
            .CountAsync(i => i.AcquisitionJobId == id, cancellationToken);

        var items = await dbContext.AcquisitionJobItems
            .AsNoTracking()
            .Where(i => i.AcquisitionJobId == id)
            .OrderBy(i => i.Id)
            .Take(500)
            .Select(i => new AdminAcquisitionJobItemDto(
                i.Id,
                i.RawUrl,
                i.NormalizedUrl,
                i.ExternalReferenceId,
                i.Outcome.ToString(),
                i.AiToolId,
                i.HttpStatusCode,
                i.ErrorCode,
                i.Message,
                i.CreatedAt,
                i.ProcessedAt))
            .ToListAsync(cancellationToken);

        return Ok(new AdminAcquisitionJobDetailDto(job, items, totalItemCount, totalItemCount > items.Count));
    }

    [HttpPost("jobs/{id:guid}/cancel")]
    [ProducesResponseType<AdminAcquisitionJobDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminAcquisitionJobDto>> CancelJob(
        Guid id,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();

        var cancelledPending = await dbContext.AcquisitionJobs
            .Where(j => j.Id == id && j.Status == AcquisitionJobStatus.Pending)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(j => j.CancellationRequested, true)
                .SetProperty(j => j.Status, AcquisitionJobStatus.Cancelled)
                .SetProperty(j => j.CompletedAt, now)
                .SetProperty(j => j.LastErrorSummary, "Cancelled by administrator."), cancellationToken);

        var flaggedProcessing = cancelledPending > 0
            ? 0
            : await dbContext.AcquisitionJobs
                .Where(j => j.Id == id && j.Status == AcquisitionJobStatus.Processing)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.CancellationRequested, true), cancellationToken);

        if (cancelledPending == 0 && flaggedProcessing == 0)
        {
            var exists = await dbContext.AcquisitionJobs
                .AsNoTracking()
                .AnyAsync(j => j.Id == id, cancellationToken);

            if (!exists)
            {
                return NotFound();
            }

            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Job cannot be cancelled",
                Detail = "Only pending or processing acquisition jobs can be cancelled.",
            });
        }

        var updated = await dbContext.AcquisitionJobs
            .AsNoTracking()
            .Include(j => j.Source)
            .SingleAsync(j => j.Id == id, cancellationToken);

        return Ok(ToJobDto(updated, updated.Source?.Name));
    }

    private bool ValidateSourceRequest(AdminAcquisitionSourceRequest request, out string normalizedBaseUrl)
    {
        normalizedBaseUrl = string.Empty;

        if (string.IsNullOrWhiteSpace(request.Name))
        {
            ModelState.AddModelError(nameof(request.Name), "Name is required.");
        }

        if (request.SourceType is not (ToolSourceType.Rss or ToolSourceType.Sitemap or ToolSourceType.GitHubDataset))
        {
            ModelState.AddModelError(nameof(request.SourceType),
                "Only Rss, Sitemap, and GitHubDataset source types are supported for automated acquisition.");
        }

        if (!urlNormalizer.TryNormalizePublicHttpUrl(request.BaseUrl, out normalizedBaseUrl, out _))
        {
            ModelState.AddModelError(nameof(request.BaseUrl),
                "Enter a valid public HTTP or HTTPS URL without embedded credentials.");
        }

        if (request.IsScheduled && (!request.ScheduleIntervalMinutes.HasValue || request.ScheduleIntervalMinutes.Value <= 0))
        {
            ModelState.AddModelError(nameof(request.ScheduleIntervalMinutes),
                "A positive schedule interval in minutes is required when scheduling is enabled.");
        }

        if (request.SourceType == ToolSourceType.GitHubDataset)
        {
            if (string.IsNullOrWhiteSpace(request.ConfigurationJson))
            {
                ModelState.AddModelError(nameof(request.ConfigurationJson),
                    "ConfigurationJson is required for GitHubDataset sources.");
            }
            else
            {
                try
                {
                    var config = JsonSerializer.Deserialize<GitHubDatasetConfig>(request.ConfigurationJson, ConfigSerializerOptions);
                    string? error = null;
                    if (config is null || !config.TryValidate(out error, out _, out _))
                    {
                        ModelState.AddModelError(nameof(request.ConfigurationJson), error ?? "Invalid GitHub dataset configuration.");
                    }
                }
                catch (JsonException)
                {
                    ModelState.AddModelError(nameof(request.ConfigurationJson), "ConfigurationJson is not valid JSON.");
                }
            }
        }

        return ModelState.IsValid;
    }

    private async Task<bool> AcquireSourceRunLockAsync(int sourceId, CancellationToken cancellationToken)
    {
        var connection = (SqlConnection)dbContext.Database.GetDbConnection();
        await dbContext.Database.OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.Transaction = (SqlTransaction?)dbContext.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock
                @Resource = @Resource,
                @LockMode = 'Exclusive',
                @LockOwner = 'Transaction',
                @LockTimeout = 5000;
            SELECT @result;
            """;
        command.Parameters.Add(new SqlParameter("@Resource", SqlDbType.NVarChar, 255)
        {
            Value = $"AICompass:RunSource:{sourceId}",
        });
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is int lockResult && lockResult >= 0;
    }

    private static async Task RollbackSafelyAsync(
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        try
        {
            await transaction.RollbackAsync(cancellationToken);
        }
        catch (Exception)
        {
            // Transaction may already be aborted by SQL Server on deadlock/cancellation.
        }
    }

    private string? GetCurrentUserId() =>
        User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");

    private static AcquisitionJobType? MapSourceTypeToJobType(ToolSourceType sourceType) =>
        sourceType switch
        {
            ToolSourceType.Rss => AcquisitionJobType.RssFeed,
            ToolSourceType.Sitemap => AcquisitionJobType.Sitemap,
            ToolSourceType.GitHubDataset => AcquisitionJobType.GitHubDataset,
            _ => null,
        };

    private static AdminAcquisitionSourceDto ToSourceDto(ToolSource source) =>
        new(
            source.Id,
            source.Name,
            source.SourceType.ToString(),
            source.BaseUrl,
            source.IsActive,
            source.IsScheduled,
            source.ScheduleIntervalMinutes,
            source.NextRunAt,
            source.AdapterKey,
            source.ConfigurationJson,
            source.CreatedAt,
            source.LastCheckedAt,
            source.LastSuccessAt,
            source.ConsecutiveFailures,
            source.LastErrorSummary);

    private static AdminAcquisitionJobDto ToJobDto(AcquisitionJob job, string? sourceName) =>
        new(
            job.Id,
            job.SourceId,
            sourceName,
            job.JobType.ToString(),
            job.TriggerType.ToString(),
            job.Status.ToString(),
            job.AttemptCount,
            job.DiscoveredCount,
            job.ProcessedCount,
            job.CreatedCount,
            job.DuplicateCount,
            job.InvalidCount,
            job.FailedCount,
            job.CancellationRequested,
            job.CreatedAt,
            job.StartedAt,
            job.CompletedAt,
            job.LastErrorSummary);
}
