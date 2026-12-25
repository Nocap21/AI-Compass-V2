using AICompass.Api.Authorization;
using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using AICompass.Api.Services.Acquisition;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Linq.Expressions;
using System.Text;
using System.Text.RegularExpressions;

namespace AICompass.Api.Controllers;

[ApiController]
[Route("api/admin")]
[Authorize(Policy = ApplicationPolicies.Admin)]
public sealed class AdminController(
    AICompassDbContext dbContext,
    IUrlNormalizer urlNormalizer,
    ILogger<AdminController> logger) : ControllerBase
{
    [HttpGet("access")]
    [ProducesResponseType<AdminAccessResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public ActionResult<AdminAccessResponse> GetAccess() => Ok(new AdminAccessResponse(true));

    [HttpGet("categories")]
    [ProducesResponseType<IReadOnlyList<AdminCategoryDto>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AdminCategoryDto>>> GetCategories(
        [FromQuery] AdminCategoryListQuery query,
        CancellationToken cancellationToken)
    {
        var categories = dbContext.Categories.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            categories = categories.Where(category => category.Name.Contains(search));
        }

        var results = await categories.OrderBy(category => category.Name).ThenBy(category => category.Id)
            .Select(category => new AdminCategoryDto(
                category.Id, category.Name, category.Slug, category.Description, category.IsActive,
                category.AiTools.Count(), category.CreatedAt, category.UpdatedAt))
            .ToListAsync(cancellationToken);
        return Ok(results);
    }

    [HttpGet("categories/{id:int}")]
    [ProducesResponseType<AdminCategoryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminCategoryDto>> GetCategory(int id, CancellationToken cancellationToken)
    {
        var category = await GetCategoryDtoAsync(id, cancellationToken);
        return category is null ? NotFound() : Ok(category);
    }

    [HttpPost("categories")]
    [ProducesResponseType<AdminCategoryDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminCategoryDto>> CreateCategory(
        AdminCategoryRequest request,
        CancellationToken cancellationToken)
    {
        if (!ValidateCategoryRequest(request)) return ValidationProblem(ModelState);
        var category = new Category
        {
            Name = request.Name.Trim(),
            Slug = await CreateUniqueCategorySlugAsync(request.Name, null, cancellationToken),
            Description = CleanOptional(request.Description),
        };
        dbContext.Categories.Add(category);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Category was modified or deleted",
                Detail = "The category was modified or deleted by another administrator. Reload and try again.",
            });
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintCollision(exception, "UX_Categories_Slug"))
        {
            logger.LogInformation("A category slug collision occurred while creating a record.");
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Category name is temporarily unavailable",
                Detail = "Please retry the request.",
            });
        }

        var result = await GetCategoryDtoAsync(category.Id, cancellationToken);
        return CreatedAtAction(nameof(GetCategory), new { id = category.Id }, result);
    }

    [HttpPut("categories/{id:int}")]
    [ProducesResponseType<AdminCategoryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AdminCategoryDto>> UpdateCategory(
        int id,
        AdminCategoryRequest request,
        CancellationToken cancellationToken)
    {
        if (!ValidateCategoryRequest(request)) return ValidationProblem(ModelState);
        var category = await dbContext.Categories.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (category is null) return NotFound();

        category.Name = request.Name.Trim();
        category.Slug = await CreateUniqueCategorySlugAsync(request.Name, id, cancellationToken);
        category.Description = CleanOptional(request.Description);
        category.UpdatedAt = DateTimeOffset.UtcNow;
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Category was modified or deleted",
                Detail = "The category was modified or deleted by another administrator. Reload and try again.",
            });
        }
        catch (DbUpdateException exception) when (IsUniqueConstraintCollision(exception, "UX_Categories_Slug"))
        {
            logger.LogInformation("A category slug collision occurred while updating a record.");
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Category name is temporarily unavailable",
                Detail = "Please retry the request.",
            });
        }
        return Ok(await GetCategoryDtoAsync(category.Id, cancellationToken));
    }

    [HttpGet("tools")]
    [ProducesResponseType<PagedResponse<AdminAiToolDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResponse<AdminAiToolDto>>> GetTools(
        [FromQuery] AdminToolListQuery query,
        CancellationToken cancellationToken)
    {
        var sortBy = (query.SortBy ?? "name").Trim();
        var sortDirection = (query.SortDirection ?? "asc").Trim();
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

        var tools = dbContext.AiTools.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            tools = tools.Where(tool =>
                tool.Name.Contains(search) ||
                tool.ShortDescription.Contains(search) ||
                tool.OfficialUrl.Contains(search) ||
                (tool.ExternalReferenceId != null && tool.ExternalReferenceId.Contains(search)));
        }
        if (query.VerificationStatus is { } verificationStatus)
            tools = tools.Where(tool => tool.VerificationStatus == verificationStatus);
        if (query.ApprovalStatus is { } approvalStatus)
            tools = tools.Where(tool => tool.ApprovalStatus == approvalStatus);
        if (query.IsPublished is { } isPublished)
            tools = tools.Where(tool => tool.IsPublished == isPublished);
        if (query.AcquisitionMethod is { } acquisitionMethod)
            tools = tools.Where(tool => tool.AcquisitionMethod == acquisitionMethod);
        if (query.SourceId is { } sourceId)
            tools = tools.Where(tool => tool.SourceId == sourceId);

        var totalCount = await tools.CountAsync(cancellationToken);
        var descending = sortDirection.Equals("desc", StringComparison.OrdinalIgnoreCase);
        var items = await OrderTools(tools, sortBy, descending)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(ToAdminAiToolDto)
            .ToListAsync(cancellationToken);
        return Ok(new PagedResponse<AdminAiToolDto>(items, query.Page, query.PageSize, totalCount,
            (int)Math.Ceiling(totalCount / (double)query.PageSize)));
    }

    [HttpGet("tools/{id:int}")]
    [ProducesResponseType<AdminAiToolDetailDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminAiToolDetailDto>> GetTool(int id, CancellationToken cancellationToken)
    {
        var tool = await dbContext.AiTools.AsNoTracking().Where(item => item.Id == id)
            .Select(item => new
            {
                Dto = new AdminAiToolDto(
                    item.Id, item.Name, item.Slug, item.ShortDescription, item.Description,
                    item.OfficialUrl, item.LogoUrl,
                    item.Category == null ? null : new PublicCategoryDto(
                        item.Category.Id, item.Category.Name, item.Category.Slug, item.Category.Description),
                    item.VerificationStatus.ToString(), item.ApprovalStatus.ToString(), item.IsPublished,
                    item.CreatedAt, item.UpdatedAt, item.AcquisitionMethod.ToString(), item.ExternalReferenceId,
                    item.SourceUrl, item.Source == null ? null : new AdminToolSourceDto(
                        item.Source.Id, item.Source.Name, item.Source.SourceType.ToString(), item.Source.BaseUrl), item.PublishedAt),
                item.NormalizedOfficialUrl,
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (tool is null)
        {
            return NotFound();
        }

        var provenance = await dbContext.AcquisitionJobItems
            .AsNoTracking()
            .Where(item => item.AiToolId == id && item.Outcome == AcquisitionItemOutcome.Created)
            .OrderBy(item => item.Id)
            .Select(item => new AdminToolAcquisitionProvenanceDto(
                item.AcquisitionJobId,
                item.RawUrl,
                item.ProcessedAt,
                item.Message))
            .FirstOrDefaultAsync(cancellationToken);

        var dto = tool.Dto;
        return Ok(new AdminAiToolDetailDto(
            dto.Id, dto.Name, dto.Slug, dto.ShortDescription, dto.Description,
            dto.OfficialUrl, dto.LogoUrl, dto.Category,
            dto.VerificationStatus, dto.ApprovalStatus, dto.IsPublished,
            dto.CreatedAt, dto.UpdatedAt, dto.AcquisitionMethod, dto.ExternalReferenceId,
            dto.SourceUrl, dto.Source, dto.PublishedAt,
            tool.NormalizedOfficialUrl, provenance));
    }

    [HttpPost("tools")]
    [ProducesResponseType<AdminAiToolDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<AdminAiToolDto>> CreateTool(
        AdminAiToolRequest request,
        CancellationToken cancellationToken)
    {
        if (!ValidateToolRequest(request, out var normalizedOfficialUrl)) return ValidationProblem(ModelState);
        if (!await ValidateCategoryAsync(request.CategoryId, cancellationToken)) return ValidationProblem(ModelState);

        var slug = await CreateUniqueSlugAsync(request.Name, cancellationToken);
        var tool = new AiTool
        {
            Name = request.Name.Trim(),
            Slug = slug,
            ShortDescription = request.ShortDescription.Trim(),
            Description = CleanOptional(request.Description),
            OfficialUrl = request.OfficialUrl.Trim(),
            NormalizedOfficialUrl = normalizedOfficialUrl,
            LogoUrl = CleanOptional(request.LogoUrl),
            CategoryId = request.CategoryId,
            AcquisitionMethod = AcquisitionMethod.Manual,
            VerificationStatus = VerificationStatus.Pending,
            ApprovalStatus = ApprovalStatus.Pending,
            IsPublished = false,
        };

        dbContext.AiTools.Add(tool);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsSlugCollision(exception))
        {
            logger.LogInformation("An AI tool slug collision occurred while creating a record.");
            return Conflict(new ProblemDetails { Status = StatusCodes.Status409Conflict, Title = "Tool name is temporarily unavailable", Detail = "Please retry the request." });
        }
        catch (DbUpdateException exception) when (IsNormalizedUrlCollision(exception))
        {
            return Conflict(new ProblemDetails { Status = StatusCodes.Status409Conflict, Title = "Official URL already exists", Detail = "An AI tool with this official URL already exists." });
        }

        var result = await GetToolDtoAsync(tool.Id, cancellationToken);
        return CreatedAtAction(nameof(GetTool), new { id = tool.Id }, result);
    }

    [HttpPut("tools/{id:int}")]
    [ProducesResponseType<AdminAiToolDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AdminAiToolDto>> UpdateTool(
        int id,
        AdminAiToolRequest request,
        CancellationToken cancellationToken)
    {
        if (!ValidateToolRequest(request, out var normalizedOfficialUrl)) return ValidationProblem(ModelState);
        if (!await ValidateCategoryAsync(request.CategoryId, cancellationToken)) return ValidationProblem(ModelState);
        var tool = await dbContext.AiTools.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (tool is null) return NotFound();

        tool.Name = request.Name.Trim();
        tool.ShortDescription = request.ShortDescription.Trim();
        tool.Description = CleanOptional(request.Description);
        tool.OfficialUrl = request.OfficialUrl.Trim();
        tool.NormalizedOfficialUrl = normalizedOfficialUrl;
        tool.LogoUrl = CleanOptional(request.LogoUrl);
        tool.CategoryId = request.CategoryId;
        tool.UpdatedAt = DateTimeOffset.UtcNow;

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Concurrent modification detected",
                Detail = "The AI tool was modified or deleted by another request. Reload and try again.",
            });
        }
        catch (DbUpdateException exception) when (IsNormalizedUrlCollision(exception))
        {
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Official URL already exists",
                Detail = "An AI tool with this official URL already exists.",
            });
        }

        return Ok(await GetToolDtoAsync(tool.Id, cancellationToken));
    }

    [HttpPost("tools/{id:int}/verification/verify")]
    public Task<ActionResult<AdminAiToolDto>> VerifyTool(int id, CancellationToken cancellationToken) =>
        ApplyLifecycleTransitionAsync(id, LifecycleTransition.Verify, cancellationToken);

    [HttpPost("tools/{id:int}/verification/reject")]
    public Task<ActionResult<AdminAiToolDto>> RejectVerification(int id, CancellationToken cancellationToken) =>
        ApplyLifecycleTransitionAsync(id, LifecycleTransition.RejectVerification, cancellationToken);

    [HttpPost("tools/{id:int}/verification/reopen")]
    public Task<ActionResult<AdminAiToolDto>> ReopenVerification(int id, CancellationToken cancellationToken) =>
        ApplyLifecycleTransitionAsync(id, LifecycleTransition.ReopenVerification, cancellationToken);

    [HttpPost("tools/{id:int}/approval/approve")]
    public Task<ActionResult<AdminAiToolDto>> ApproveTool(int id, CancellationToken cancellationToken) =>
        ApplyLifecycleTransitionAsync(id, LifecycleTransition.Approve, cancellationToken);

    [HttpPost("tools/{id:int}/approval/reject")]
    public Task<ActionResult<AdminAiToolDto>> RejectApproval(int id, CancellationToken cancellationToken) =>
        ApplyLifecycleTransitionAsync(id, LifecycleTransition.RejectApproval, cancellationToken);

    [HttpPost("tools/{id:int}/approval/reopen")]
    public Task<ActionResult<AdminAiToolDto>> ReopenApproval(int id, CancellationToken cancellationToken) =>
        ApplyLifecycleTransitionAsync(id, LifecycleTransition.ReopenApproval, cancellationToken);

    [HttpPost("tools/{id:int}/publication/publish")]
    [ProducesResponseType<AdminAiToolDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<AdminAiToolDto>> PublishTool(int id, CancellationToken cancellationToken) =>
        ApplyPublicationTransitionAsync(id, publish: true, cancellationToken);

    [HttpPost("tools/{id:int}/publication/unpublish")]
    [ProducesResponseType<AdminAiToolDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<AdminAiToolDto>> UnpublishTool(int id, CancellationToken cancellationToken) =>
        ApplyPublicationTransitionAsync(id, publish: false, cancellationToken);

    private async Task<ActionResult<AdminAiToolDto>> ApplyPublicationTransitionAsync(
        int id, bool publish, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var tool = await dbContext.AiTools.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (tool is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound();
        }

        var eligible = tool.VerificationStatus == VerificationStatus.Verified &&
                       tool.ApprovalStatus == ApprovalStatus.Approved;
        if ((publish && (!eligible || tool.IsPublished)) || (!publish && !tool.IsPublished))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = publish ? "Tool is not ready for publication" : "Tool is not published",
                Detail = publish
                    ? "Only verified, approved, unpublished tools can be published."
                    : "Only currently published tools can be unpublished.",
            });
        }

        tool.IsPublished = publish;
        tool.PublishedAt = publish ? DateTimeOffset.UtcNow : null;
        tool.UpdatedAt = DateTimeOffset.UtcNow;

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            try { await transaction.RollbackAsync(CancellationToken.None); } catch { }
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Concurrent modification detected",
                Detail = "The AI tool was modified by another request. Reload and try again.",
            });
        }
        catch (DbUpdateException exception) when (IsDeadlock(exception))
        {
            try { await transaction.RollbackAsync(CancellationToken.None); } catch { }
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Concurrent update conflict",
                Detail = "The AI tool could not be updated due to a concurrent operation. Please retry.",
            });
        }

        return Ok(await GetToolDtoAsync(tool.Id, cancellationToken));
    }

    private async Task<ActionResult<AdminAiToolDto>> ApplyLifecycleTransitionAsync(
        int id, LifecycleTransition transition, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var tool = await dbContext.AiTools.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (tool is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound();
        }

        var valid = transition switch
        {
            LifecycleTransition.Verify when tool.VerificationStatus == VerificationStatus.Pending =>
                SetVerification(tool, VerificationStatus.Verified),
            LifecycleTransition.RejectVerification when tool.VerificationStatus is VerificationStatus.Pending or VerificationStatus.Verified =>
                RejectVerificationState(tool),
            LifecycleTransition.ReopenVerification when tool.VerificationStatus == VerificationStatus.Rejected =>
                SetVerification(tool, VerificationStatus.Pending),
            LifecycleTransition.Approve when tool.VerificationStatus == VerificationStatus.Verified && tool.ApprovalStatus == ApprovalStatus.Pending =>
                SetApproval(tool, ApprovalStatus.Approved),
            LifecycleTransition.RejectApproval when tool.VerificationStatus == VerificationStatus.Verified && tool.ApprovalStatus == ApprovalStatus.Pending =>
                RejectApprovalState(tool),
            LifecycleTransition.ReopenApproval when tool.VerificationStatus == VerificationStatus.Verified && tool.ApprovalStatus == ApprovalStatus.Rejected =>
                SetApproval(tool, ApprovalStatus.Pending),
            _ => false,
        };

        if (!valid)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Lifecycle transition is not allowed",
                Detail = "The tool's current verification and approval states do not allow this action.",
            });
        }

        tool.UpdatedAt = DateTimeOffset.UtcNow;

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            try { await transaction.RollbackAsync(CancellationToken.None); } catch { }
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Concurrent modification detected",
                Detail = "The AI tool was modified by another request. Reload and try again.",
            });
        }
        catch (DbUpdateException exception) when (IsDeadlock(exception))
        {
            try { await transaction.RollbackAsync(CancellationToken.None); } catch { }
            return Conflict(new ProblemDetails
            {
                Status = StatusCodes.Status409Conflict,
                Title = "Concurrent update conflict",
                Detail = "The AI tool could not be updated due to a concurrent operation. Please retry.",
            });
        }

        return Ok(await GetToolDtoAsync(tool.Id, cancellationToken));
    }

    private static bool SetVerification(AiTool tool, VerificationStatus status)
    {
        tool.VerificationStatus = status;
        return true;
    }

    private static bool RejectVerificationState(AiTool tool)
    {
        tool.VerificationStatus = VerificationStatus.Rejected;
        tool.ApprovalStatus = ApprovalStatus.Pending;
        tool.IsPublished = false;
        tool.PublishedAt = null;
        return true;
    }

    private static bool SetApproval(AiTool tool, ApprovalStatus status)
    {
        tool.ApprovalStatus = status;
        return true;
    }

    private static bool RejectApprovalState(AiTool tool)
    {
        tool.ApprovalStatus = ApprovalStatus.Rejected;
        if (tool.IsPublished)
        {
            tool.IsPublished = false;
            tool.PublishedAt = null;
        }
        return true;
    }

    private async Task<bool> ValidateCategoryAsync(int? categoryId, CancellationToken cancellationToken)
    {
        if (categoryId is null) return true;
        if (await dbContext.Categories.AnyAsync(category => category.Id == categoryId && category.IsActive, cancellationToken))
            return true;
        ModelState.AddModelError(nameof(AdminAiToolRequest.CategoryId), "Select an active category.");
        return false;
    }

    private bool ValidateToolRequest(AdminAiToolRequest request, out string normalizedOfficialUrl)
    {
        normalizedOfficialUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(request.Name))
            ModelState.AddModelError(nameof(request.Name), "Name is required.");
        if (string.IsNullOrWhiteSpace(request.ShortDescription))
            ModelState.AddModelError(nameof(request.ShortDescription), "Short description is required.");
        if (!urlNormalizer.TryNormalizePublicHttpUrl(request.OfficialUrl, out normalizedOfficialUrl, out _))
            ModelState.AddModelError(nameof(request.OfficialUrl), "Enter a valid public HTTP or HTTPS URL without embedded credentials.");
        if (!string.IsNullOrWhiteSpace(request.LogoUrl) &&
            !urlNormalizer.TryNormalizePublicHttpUrl(request.LogoUrl, out _, out _))
            ModelState.AddModelError(nameof(request.LogoUrl), "Enter a valid public HTTP or HTTPS URL without embedded credentials.");
        return ModelState.IsValid;
    }

    private async Task<string> CreateUniqueSlugAsync(string name, CancellationToken cancellationToken)
    {
        var root = Slugify(name, 200, "ai-tool");
        var slug = root;
        for (var suffix = 2; await dbContext.AiTools.AnyAsync(tool => tool.Slug == slug, cancellationToken); suffix++)
        {
            var ending = $"-{suffix}";
            slug = $"{root[..Math.Min(root.Length, 200 - ending.Length)].TrimEnd('-')}{ending}";
        }
        return slug;
    }

    private async Task<string> CreateUniqueCategorySlugAsync(string name, int? excludedId, CancellationToken cancellationToken)
    {
        var root = Slugify(name, 160, "category");
        var slug = root;
        for (var suffix = 2; await dbContext.Categories.AnyAsync(category =>
                   category.Slug == slug && (!excludedId.HasValue || category.Id != excludedId.Value), cancellationToken); suffix++)
        {
            var ending = $"-{suffix}";
            slug = $"{root[..Math.Min(root.Length, 160 - ending.Length)].TrimEnd('-')}{ending}";
        }
        return slug;
    }

    private static string Slugify(string name, int maxLength, string fallback)
    {
        var normalized = name.Normalize(NormalizationForm.FormD);
        var ascii = new string(normalized.Where(character => char.GetUnicodeCategory(character) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray());
        var slug = Regex.Replace(ascii.ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
        if (slug.Length == 0) slug = fallback;
        return slug.Length > maxLength ? slug[..maxLength].TrimEnd('-') : slug;
    }

    private bool ValidateCategoryRequest(AdminCategoryRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
            ModelState.AddModelError(nameof(request.Name), "Name is required.");
        if (request.Description?.Length > 2000)
            ModelState.AddModelError(nameof(request.Description), "Description cannot exceed 2000 characters.");
        return ModelState.IsValid;
    }

    private async Task<AdminCategoryDto?> GetCategoryDtoAsync(int id, CancellationToken cancellationToken) =>
        await dbContext.Categories.AsNoTracking().Where(category => category.Id == id)
            .Select(category => new AdminCategoryDto(
                category.Id, category.Name, category.Slug, category.Description, category.IsActive,
                category.AiTools.Count(), category.CreatedAt, category.UpdatedAt))
            .SingleOrDefaultAsync(cancellationToken);

    private static readonly Expression<Func<AiTool, AdminAiToolDto>> ToAdminAiToolDto = item => new AdminAiToolDto(
        item.Id, item.Name, item.Slug, item.ShortDescription, item.Description,
        item.OfficialUrl, item.LogoUrl,
        item.Category == null ? null : new PublicCategoryDto(
            item.Category.Id, item.Category.Name, item.Category.Slug, item.Category.Description),
        item.VerificationStatus.ToString(), item.ApprovalStatus.ToString(), item.IsPublished,
        item.CreatedAt, item.UpdatedAt, item.AcquisitionMethod.ToString(), item.ExternalReferenceId,
        item.SourceUrl, item.Source == null ? null : new AdminToolSourceDto(
            item.Source.Id, item.Source.Name, item.Source.SourceType.ToString(), item.Source.BaseUrl), item.PublishedAt);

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

    private async Task<AdminAiToolDto> GetToolDtoAsync(int id, CancellationToken cancellationToken) =>
        await dbContext.AiTools.AsNoTracking().Where(item => item.Id == id)
            .Select(ToAdminAiToolDto)
            .SingleAsync(cancellationToken);

    private static string? CleanOptional(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool IsDeadlock(Exception exception) =>
        exception is SqlException { Number: 1205 } ||
        exception.InnerException is SqlException { Number: 1205 };

    private static bool IsSlugCollision(DbUpdateException exception) => IsUniqueConstraintCollision(exception, "UX_AiTools_Slug");

    private static bool IsNormalizedUrlCollision(DbUpdateException exception) =>
        IsUniqueConstraintCollision(exception, "UX_AiTools_NormalizedOfficialUrl");

    private static bool IsUniqueConstraintCollision(DbUpdateException exception, string indexName) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 } sqlException &&
        sqlException.Message.Contains(indexName, StringComparison.OrdinalIgnoreCase);

    private enum LifecycleTransition { Verify, RejectVerification, ReopenVerification, Approve, RejectApproval, ReopenApproval }
}

public sealed record AdminAccessResponse(bool AccessGranted);
