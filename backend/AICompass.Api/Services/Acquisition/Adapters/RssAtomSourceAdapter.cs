using System.Xml;
using System.Xml.Linq;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.Extensions.Options;

namespace AICompass.Api.Services.Acquisition.Adapters;

public sealed class RssAtomSourceAdapter(
    ISafeHttpFetcher httpFetcher,
    IOptions<AcquisitionOptions> options) : IAcquisitionSourceAdapter
{
    private static readonly string[] AllowedFeedMediaTypes =
    [
        "application/rss+xml",
        "application/atom+xml",
        "application/xml",
        "text/xml",
    ];

    public AcquisitionJobType JobType => AcquisitionJobType.RssFeed;

    public async Task<SourceDiscoveryResult> DiscoverAsync(
        AcquisitionJob job,
        ToolSource? source,
        CancellationToken cancellationToken)
    {
        if (source is null || string.IsNullOrWhiteSpace(source.BaseUrl))
        {
            return new SourceDiscoveryResult(false, [], "MISSING_SOURCE_URL", "RSS/Atom source URL is missing.", false);
        }

        var fetchResult = await httpFetcher.FetchAsync(
            source.BaseUrl,
            new SafeHttpFetchRequestOptions(
                AllowedFeedMediaTypes,
                options.Value.MaxFeedOrDatasetResponseBytes,
                "application/rss+xml, application/atom+xml, application/xml, text/xml"),
            cancellationToken);

        if (!fetchResult.Succeeded)
        {
            return new SourceDiscoveryResult(
                false, [], fetchResult.ErrorCode, fetchResult.ErrorMessage, fetchResult.IsTransientFailure);
        }

        try
        {
            var document = XmlSecurityHelper.ParseSecureXml(fetchResult.Content);
            var candidates = ParseFeedDocument(document, fetchResult.FinalUrl, options.Value.MaxUrlsPerJob);
            return new SourceDiscoveryResult(true, candidates, null, null, false);
        }
        catch (XmlException)
        {
            return new SourceDiscoveryResult(false, [], "INVALID_XML", "Feed XML is invalid or violates XML security policy.", false);
        }
    }

    public static IReadOnlyList<AcquisitionCandidateSeed> ParseFeedDocument(
        XDocument document,
        string feedUrl,
        int maxItems)
    {
        var root = document.Root;
        if (root is null)
        {
            return [];
        }

        var seeds = new List<AcquisitionCandidateSeed>();
        var cap = Math.Max(1, maxItems);

        if (root.Name.LocalName.Equals("rss", StringComparison.OrdinalIgnoreCase))
        {
            var items = root.Element("channel")?.Elements("item") ?? [];
            foreach (var item in items)
            {
                if (seeds.Count >= cap) break;

                var link = item.Element("link")?.Value?.Trim();
                if (string.IsNullOrWhiteSpace(link)) continue;

                var guid = item.Element("guid")?.Value?.Trim();
                var title = item.Element("title")?.Value?.Trim();
                var description = item.Element("description")?.Value?.Trim();
                var category = item.Element("category")?.Value?.Trim();

                seeds.Add(new AcquisitionCandidateSeed(
                    link,
                    feedUrl,
                    string.IsNullOrWhiteSpace(guid) ? link : guid,
                    title,
                    null,
                    description,
                    null,
                    category,
                    [],
                    null,
                    [],
                    AcquisitionMethod.AutomatedDiscovery,
                    RequiresHtmlFetch: true));
            }
        }
        else if (root.Name.LocalName.Equals("feed", StringComparison.OrdinalIgnoreCase))
        {
            var ns = root.Name.Namespace;
            foreach (var entry in root.Elements(ns + "entry"))
            {
                if (seeds.Count >= cap) break;

                var link = entry.Elements(ns + "link")
                    .FirstOrDefault(l =>
                        string.IsNullOrEmpty(l.Attribute("rel")?.Value) ||
                        l.Attribute("rel")?.Value == "alternate")
                    ?.Attribute("href")?.Value?.Trim();

                if (string.IsNullOrWhiteSpace(link)) continue;

                var id = entry.Element(ns + "id")?.Value?.Trim();
                var title = entry.Element(ns + "title")?.Value?.Trim();
                var summary = entry.Element(ns + "summary")?.Value?.Trim()
                              ?? entry.Element(ns + "content")?.Value?.Trim();
                var category = entry.Element(ns + "category")?.Attribute("term")?.Value?.Trim()
                               ?? entry.Element(ns + "category")?.Value?.Trim();

                seeds.Add(new AcquisitionCandidateSeed(
                    link,
                    feedUrl,
                    string.IsNullOrWhiteSpace(id) ? link : id,
                    title,
                    null,
                    summary,
                    null,
                    category,
                    [],
                    null,
                    [],
                    AcquisitionMethod.AutomatedDiscovery,
                    RequiresHtmlFetch: true));
            }
        }

        return seeds;
    }
}
