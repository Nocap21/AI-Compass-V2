using AICompass.Api.Models.Enums;

namespace AICompass.Api.Services.Acquisition;

public sealed record AcquisitionCandidateSeed(
    string RawUrl,
    string? SourceUrl,
    string? ExternalReferenceId,
    string? Name,
    string? ShortDescription,
    string? Description,
    string? LogoUrl,
    string? CategoryHint,
    IReadOnlyList<string> Tags,
    string? PricingInfo,
    IReadOnlyList<string> SocialLinks,
    AcquisitionMethod AcquisitionMethod,
    bool RequiresHtmlFetch = true);

public sealed record ExtractedPageMetadata(
    string? Name,
    string? Description,
    string? CanonicalUrl,
    string? OgTitle,
    string? OgDescription,
    string? OgImage,
    string? TwitterTitle,
    string? TwitterDescription,
    string? TwitterImage,
    string? LogoUrl,
    IReadOnlyList<string> Tags,
    string? CategoryHint,
    string? PricingInfo,
    IReadOnlyList<string> SocialLinks);

public sealed record ValidatedToolCandidate(
    string Name,
    string ShortDescription,
    string? Description,
    string OfficialUrl,
    string NormalizedOfficialUrl,
    string? LogoUrl,
    int? CategoryId,
    int? SourceId,
    string? SourceUrl,
    string? ExternalReferenceId,
    AcquisitionMethod AcquisitionMethod);

public sealed record CandidateValidationResult(
    bool IsValid,
    ValidatedToolCandidate? Candidate,
    string? ErrorCode,
    string? ErrorMessage);

public sealed record DuplicateCheckResult(
    bool IsDuplicate,
    int? ExistingToolId,
    string? Reason);
