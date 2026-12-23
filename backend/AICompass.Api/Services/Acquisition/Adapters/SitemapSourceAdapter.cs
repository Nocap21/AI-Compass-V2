using System.Xml;
using System.Xml.Linq;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.Extensions.Options;

namespace AICompass.Api.Services.Acquisition.Adapters;

public sealed class SitemapSourceAdapter(
    ISafeHttpFetcher httpFetcher,
    IOptions<AcquisitionOptions> options) : IAcquisitionSourceAdapter
{
    private const int MaxChildSitemaps = 10;

    private static readonly string[] AllowedSitemapMediaTypes =
    [
        "application/xml",
        "text/xml",
    ];

    public AcquisitionJobType JobType => AcquisitionJobType.Sitemap;

    public async Task<SourceDiscoveryResult> DiscoverAsync(
        AcquisitionJob job,
        ToolSource? source,
        CancellationToken cancellationToken)
    {
        if (source is null || string.IsNullOrWhiteSpace(source.BaseUrl))
        {
            return new SourceDiscoveryResult(false, [], "MISSING_SOURCE_URL", "Sitemap source URL is missing.", false);
        }

        var maxUrls = Math.Max(1, options.Value.MaxUrlsPerJob);
        var fetchResult = await httpFetcher.FetchAsync(
            source.BaseUrl,
            new SafeHttpFetchRequestOptions(
                AllowedSitemapMediaTypes,
                options.Value.MaxFeedOrDatasetResponseBytes,
                "application/xml, text/xml"),
            cancellationToken);

        if (!fetchResult.Succeeded)
        {
            return new SourceDiscoveryResult(
                false, [], fetchResult.ErrorCode, fetchResult.ErrorMessage, fetchResult.IsTransientFailure);
        }

        try
        {
            var document = XmlSecurityHelper.ParseSecureXml(fetchResult.Content);
            var (urls, childSitemaps) = ParseSitemapDocument(document, maxUrls);

            var seeds = new List<AcquisitionCandidateSeed>();
            AddSeeds(seeds, urls, fetchResult.FinalUrl, maxUrls);

            foreach (var childSitemapUrl in childSitemaps.Take(MaxChildSitemaps))
            {
                if (seeds.Count >= maxUrls) break;

                var childResult = await httpFetcher.FetchAsync(
                    childSitemapUrl,
                    new SafeHttpFetchRequestOptions(
                        AllowedSitemapMediaTypes,
                        options.Value.MaxFeedOrDatasetResponseBytes,
                        "application/xml, text/xml"),
                    cancellationToken);

                if (!childResult.Succeeded) continue;

                try
                {
                    var childDoc = XmlSecurityHelper.ParseSecureXml(childResult.Content);
                    var (childUrls, _) = ParseSitemapDocument(childDoc, maxUrls - seeds.Count);
                    AddSeeds(seeds, childUrls, childResult.FinalUrl, maxUrls);
                }
                catch (XmlException)
                {
                    // Skip malformed child sitemap without aborting the entire run.
                }
            }

            return new SourceDiscoveryResult(true, seeds, null, null, false);
        }
        catch (XmlException)
        {
            return new SourceDiscoveryResult(false, [], "INVALID_XML", "Sitemap XML is invalid or violates XML security policy.", false);
        }
    }

    public static (IReadOnlyList<string> Urls, IReadOnlyList<string> ChildSitemaps) ParseSitemapDocument(
        XDocument document,
        int maxUrls)
    {
        var root = document.Root;
        if (root is null)
        {
            return ([], []);
        }

        var ns = root.Name.Namespace;
        var cap = Math.Max(1, maxUrls);

        if (root.Name.LocalName.Equals("urlset", StringComparison.OrdinalIgnoreCase))
        {
            var urls = root.Elements(ns + "url")
                .Select(el => el.Element(ns + "loc")?.Value?.Trim())
                .Where(loc => !string.IsNullOrWhiteSpace(loc))
                .Select(loc => loc!)
                .Take(cap)
                .ToArray();

            return (urls, []);
        }

        if (root.Name.LocalName.Equals("sitemapindex", StringComparison.OrdinalIgnoreCase))
        {
            var childSitemaps = root.Elements(ns + "sitemap")
                .Select(el => el.Element(ns + "loc")?.Value?.Trim())
                .Where(loc => !string.IsNullOrWhiteSpace(loc))
                .Select(loc => loc!)
                .Take(MaxChildSitemaps)
                .ToArray();

            return ([], childSitemaps);
        }

        return ([], []);
    }

    private static void AddSeeds(
        List<AcquisitionCandidateSeed> seeds,
        IReadOnlyList<string> urls,
        string sitemapUrl,
        int maxUrls)
    {
        foreach (var url in urls)
        {
            if (seeds.Count >= maxUrls) break;

            seeds.Add(new AcquisitionCandidateSeed(
                url,
                sitemapUrl,
                null,
                null,
                null,
                null,
                null,
                null,
                [],
                null,
                [],
                AcquisitionMethod.AutomatedDiscovery,
                RequiresHtmlFetch: true));
        }
    }
}
