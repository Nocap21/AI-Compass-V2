using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace AICompass.Api.Services.Acquisition;

public interface IHtmlMetadataExtractor
{
    ExtractedPageMetadata Extract(string html, string baseUrl);
}

public sealed class HtmlMetadataExtractor : IHtmlMetadataExtractor
{
    private static readonly string[] SocialDomains =
    [
        "github.com",
        "x.com",
        "twitter.com",
        "linkedin.com",
        "discord.gg",
        "discord.com",
        "youtube.com",
    ];

    public ExtractedPageMetadata Extract(string html, string baseUrl)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return new ExtractedPageMetadata(null, null, null, null, null, null, null, null, null, null, [], null, null, []);
        }

        var parser = new HtmlParser();
        using var document = parser.ParseDocument(html);
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri);

        var ogTitle = GetMetaContent(document, "property", "og:title");
        var ogDescription = GetMetaContent(document, "property", "og:description");
        var ogImage = ResolveUrl(GetMetaContent(document, "property", "og:image"), baseUri);
        var ogSiteName = GetMetaContent(document, "property", "og:site_name");
        var ogUrl = ResolveUrl(GetMetaContent(document, "property", "og:url"), baseUri);

        var twitterTitle = GetMetaContent(document, "name", "twitter:title");
        var twitterDescription = GetMetaContent(document, "name", "twitter:description");
        var twitterImage = ResolveUrl(GetMetaContent(document, "name", "twitter:image"), baseUri);

        var metaDescription = GetMetaContent(document, "name", "description");
        var pageTitle = CleanText(document.Title);
        var h1Text = CleanText(document.QuerySelector("h1")?.TextContent);

        var canonicalHref = document.QuerySelector("link[rel='canonical']")?.GetAttribute("href");
        var canonicalUrl = ResolveUrl(canonicalHref, baseUri) ?? ogUrl;

        var iconHref =
            document.QuerySelector("link[rel='apple-touch-icon']")?.GetAttribute("href") ??
            document.QuerySelector("link[rel='icon']")?.GetAttribute("href") ??
            document.QuerySelector("link[rel='shortcut icon']")?.GetAttribute("href");
        var logoUrl = ogImage ?? twitterImage ?? ResolveUrl(iconHref, baseUri);

        var name = FirstNonEmpty(ogSiteName, ogTitle, twitterTitle, pageTitle, h1Text);
        var description = FirstNonEmpty(metaDescription, ogDescription, twitterDescription);

        var tags = ExtractTags(document);
        var categoryHint = FirstNonEmpty(
            GetMetaContent(document, "property", "article:section"),
            GetMetaContent(document, "name", "category"));

        var pricingInfo = FirstNonEmpty(
            GetMetaContent(document, "name", "pricing"),
            GetMetaContent(document, "property", "product:price:amount"));

        var socialLinks = ExtractSocialLinks(document, baseUri);

        return new ExtractedPageMetadata(
            name,
            description,
            canonicalUrl,
            ogTitle,
            ogDescription,
            ogImage,
            twitterTitle,
            twitterDescription,
            twitterImage,
            logoUrl,
            tags,
            categoryHint,
            pricingInfo,
            socialLinks);
    }

    private static string? GetMetaContent(IDocument document, string attributeName, string attributeValue)
    {
        var element = document.QuerySelector($"meta[{attributeName}='{attributeValue}']");
        return CleanText(element?.GetAttribute("content"));
    }

    private static IReadOnlyList<string> ExtractTags(IDocument document)
    {
        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var keywords = GetMetaContent(document, "name", "keywords");
        if (!string.IsNullOrWhiteSpace(keywords))
        {
            foreach (var part in keywords.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (part.Length is > 0 and <= 64)
                {
                    tags.Add(part);
                }
            }
        }

        foreach (var tagMeta in document.QuerySelectorAll("meta[property='article:tag']"))
        {
            var content = CleanText(tagMeta.GetAttribute("content"));
            if (!string.IsNullOrWhiteSpace(content) && content.Length <= 64)
            {
                tags.Add(content);
            }
        }

        return tags.Take(20).ToArray();
    }

    private static IReadOnlyList<string> ExtractSocialLinks(IDocument document, Uri? baseUri)
    {
        var links = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var anchor in document.QuerySelectorAll("a[href]"))
        {
            var resolved = ResolveUrl(anchor.GetAttribute("href"), baseUri);
            if (resolved is null || !Uri.TryCreate(resolved, UriKind.Absolute, out var uri))
            {
                continue;
            }

            if (SocialDomains.Any(domain =>
                    uri.Host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                    uri.Host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase)))
            {
                links.Add(resolved);
                if (links.Count >= 10)
                {
                    break;
                }
            }
        }

        return links.ToArray();
    }

    private static string? ResolveUrl(string? raw, Uri? baseUri)
    {
        var cleaned = CleanText(raw);
        if (string.IsNullOrWhiteSpace(cleaned))
        {
            return null;
        }

        if (Uri.TryCreate(cleaned, UriKind.Absolute, out var absolute))
        {
            return absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps
                ? absolute.AbsoluteUri
                : null;
        }

        if (baseUri is not null && Uri.TryCreate(baseUri, cleaned, out var combined))
        {
            return combined.Scheme == Uri.UriSchemeHttp || combined.Scheme == Uri.UriSchemeHttps
                ? combined.AbsoluteUri
                : null;
        }

        return null;
    }

    private static string? CleanText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var collapsed = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return string.IsNullOrWhiteSpace(collapsed) ? null : collapsed;
    }

    private static string? FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
}
