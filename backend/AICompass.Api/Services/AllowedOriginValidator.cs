using AICompass.Api.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace AICompass.Api.Services;

public sealed class AllowedOriginValidator
{
    private readonly HashSet<string> allowedOrigins;

    public AllowedOriginValidator(IOptions<AllowedOriginsOptions> options)
    {
        allowedOrigins = options.Value.Origins
            .Select(origin => TryNormalize(origin, out var normalized) ? normalized : string.Empty)
            .Where(origin => origin.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public bool IsAllowed(StringValues originHeader)
    {
        if (originHeader.Count != 1 || !TryNormalize(originHeader[0], out var origin))
        {
            return false;
        }

        return allowedOrigins.Contains(origin);
    }

    internal static bool TryNormalize(string? value, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(value) ||
            !string.Equals(value, value.Trim(), StringComparison.Ordinal) ||
            value.Contains('*') ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(uri.Host) ||
            !string.IsNullOrEmpty(uri.UserInfo) ||
            uri.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(uri.Query) ||
            !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        var authority = uri.GetLeftPart(UriPartial.Authority);
        if (!string.Equals(value, authority, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        normalized = authority;
        return true;
    }
}
