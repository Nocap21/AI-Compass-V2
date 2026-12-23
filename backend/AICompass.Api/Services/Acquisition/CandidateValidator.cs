namespace AICompass.Api.Services.Acquisition;

public interface ICandidateValidator
{
    CandidateValidationResult Validate(
        string officialUrl,
        ExtractedPageMetadata? pageMetadata,
        AcquisitionCandidateSeed seed,
        int? categoryId,
        int? sourceId);
}

public sealed class BalancedMetadataValidator(IUrlNormalizer urlNormalizer) : ICandidateValidator
{
    private const int MaxNameLength = 200;
    private const int MaxShortDescriptionLength = 500;
    private const int MaxDescriptionLength = 4000;

    public CandidateValidationResult Validate(
        string officialUrl,
        ExtractedPageMetadata? pageMetadata,
        AcquisitionCandidateSeed seed,
        int? categoryId,
        int? sourceId)
    {
        if (!urlNormalizer.TryNormalizePublicHttpUrl(officialUrl, out var normalizedOfficialUrl, out var urlError))
        {
            return new CandidateValidationResult(false, null, urlError ?? "INVALID_URL", "Official URL is not a valid public HTTP/HTTPS URL.");
        }

        var rawName = FirstNonEmpty(seed.Name, pageMetadata?.Name);
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return new CandidateValidationResult(false, null, "MISSING_NAME", "Tool name is required.");
        }

        var name = Truncate(rawName.Trim(), MaxNameLength);

        var rawDescription = FirstNonEmpty(seed.Description, pageMetadata?.Description);
        var rawShortDescription = FirstNonEmpty(seed.ShortDescription, rawDescription);

        if (string.IsNullOrWhiteSpace(rawShortDescription))
        {
            return new CandidateValidationResult(false, null, "MISSING_DESCRIPTION", "A usable tool description is required.");
        }

        var shortDescription = Truncate(rawShortDescription.Trim(), MaxShortDescriptionLength);
        var description = string.IsNullOrWhiteSpace(rawDescription)
            ? null
            : Truncate(rawDescription.Trim(), MaxDescriptionLength);

        var rawLogoUrl = FirstNonEmpty(seed.LogoUrl, pageMetadata?.LogoUrl);
        string? validatedLogoUrl = null;
        if (!string.IsNullOrWhiteSpace(rawLogoUrl) &&
            urlNormalizer.TryNormalizePublicHttpUrl(rawLogoUrl, out var normalizedLogo, out _))
        {
            validatedLogoUrl = normalizedLogo;
        }

        string? validatedSourceUrl = null;
        if (!string.IsNullOrWhiteSpace(seed.SourceUrl) &&
            urlNormalizer.TryNormalizePublicHttpUrl(seed.SourceUrl, out var normalizedSource, out _))
        {
            validatedSourceUrl = normalizedSource;
        }

        var externalRef = string.IsNullOrWhiteSpace(seed.ExternalReferenceId)
            ? null
            : Truncate(seed.ExternalReferenceId.Trim(), 256);

        var candidate = new ValidatedToolCandidate(
            name,
            shortDescription,
            description,
            normalizedOfficialUrl,
            normalizedOfficialUrl,
            validatedLogoUrl,
            categoryId,
            sourceId,
            validatedSourceUrl,
            externalRef,
            seed.AcquisitionMethod);

        return new CandidateValidationResult(true, candidate, null, null);
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength].TrimEnd();
}
