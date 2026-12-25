namespace AICompass.Api.Services.Acquisition;

public interface IUrlNormalizer
{
    bool TryNormalizePublicHttpUrl(string? rawUrl, out string normalizedUrl, out string? errorCode);
}

public sealed class UrlNormalizer : IUrlNormalizer
{
    private const int MaxUrlLength = 2048;

    private static readonly HashSet<string> TrackingQueryParameters = new(StringComparer.OrdinalIgnoreCase)
    {
        "utm_source",
        "utm_medium",
        "utm_campaign",
        "utm_term",
        "utm_content",
        "utm_id",
        "ref",
        "fbclid",
        "gclid",
        "mc_cid",
        "mc_eid",
    };

    public bool TryNormalizePublicHttpUrl(string? rawUrl, out string normalizedUrl, out string? errorCode)
    {
        normalizedUrl = string.Empty;

        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            errorCode = "INVALID_URL";
            return false;
        }

        var trimmed = rawUrl.Trim();
        if (trimmed.Length > MaxUrlLength)
        {
            errorCode = "URL_TOO_LONG";
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            errorCode = "INVALID_URL";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        {
            errorCode = "UNSUPPORTED_SCHEME";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            errorCode = "EMBEDDED_CREDENTIALS_NOT_ALLOWED";
            return false;
        }

        if (string.IsNullOrWhiteSpace(uri.Host))
        {
            errorCode = "INVALID_URL";
            return false;
        }

        var scheme = uri.Scheme.ToLowerInvariant();
        var host = uri.IdnHost.ToLowerInvariant();
        var isDefaultPort = uri.IsDefaultPort ||
                            (scheme == Uri.UriSchemeHttp && uri.Port == 80) ||
                            (scheme == Uri.UriSchemeHttps && uri.Port == 443);

        var path = uri.AbsolutePath;
        if (string.IsNullOrEmpty(path))
        {
            path = "/";
        }
        else if (path.Length > 1 && path.EndsWith('/'))
        {
            path = path.TrimEnd('/');
        }

        if (!TryFilterQueryString(uri.Query, out var query))
        {
            errorCode = "INVALID_URL";
            return false;
        }

        var builder = new UriBuilder(scheme, host)
        {
            Port = isDefaultPort ? -1 : uri.Port,
            Path = path,
            Query = query,
            Fragment = string.Empty,
        };

        var candidate = builder.Uri.AbsoluteUri;
        if (candidate.Length > MaxUrlLength)
        {
            errorCode = "URL_TOO_LONG";
            return false;
        }

        normalizedUrl = candidate;
        errorCode = null;
        return true;
    }

    private static bool TryFilterQueryString(string rawQuery, out string filteredQuery)
    {
        filteredQuery = string.Empty;
        if (string.IsNullOrWhiteSpace(rawQuery) || rawQuery == "?")
        {
            return true;
        }

        var trimmed = rawQuery.TrimStart('?');
        var parts = trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries);
        var kept = new List<string>(parts.Length);

        foreach (var part in parts)
        {
            var eqIndex = part.IndexOf('=');
            var key = eqIndex >= 0 ? part[..eqIndex] : part;
            string decodedKey;
            try
            {
                decodedKey = Uri.UnescapeDataString(key);
            }
            catch (UriFormatException)
            {
                return false;
            }

            if (!TrackingQueryParameters.Contains(decodedKey))
            {
                kept.Add(part);
            }
        }

        filteredQuery = kept.Count == 0 ? string.Empty : string.Join('&', kept);
        return true;
    }
}
