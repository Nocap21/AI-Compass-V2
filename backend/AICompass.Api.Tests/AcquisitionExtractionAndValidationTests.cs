using System.Text;
using System.Xml;
using AICompass.Api.Models.Enums;
using AICompass.Api.Services.Acquisition;
using AICompass.Api.Services.Acquisition.Adapters;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class AcquisitionExtractionAndValidationTests
{
    [Fact]
    public void HtmlMetadataExtractor_ExtractsOpenGraphCanonicalLogoTagsAndSocials()
    {
        const string html = """
            <!doctype html>
            <html>
            <head>
              <title>Fallback Title</title>
              <meta property="og:site_name" content="CompassAI" />
              <meta name="description" content="An AI workflow assistant for developers." />
              <meta property="og:image" content="/assets/logo.png" />
              <meta name="keywords" content="ai, coding, automation" />
              <meta property="article:section" content="Developer Tools" />
              <meta name="pricing" content="Freemium" />
              <link rel="canonical" href="https://compass.example.com/app" />
            </head>
            <body>
              <a href="https://github.com/compass/ai">GitHub</a>
            </body>
            </html>
            """;

        var extractor = new HtmlMetadataExtractor();
        var meta = extractor.Extract(html, "https://compass.example.com/landing");

        Assert.Equal("CompassAI", meta.Name);
        Assert.Equal("An AI workflow assistant for developers.", meta.Description);
        Assert.Equal("https://compass.example.com/app", meta.CanonicalUrl);
        Assert.Equal("https://compass.example.com/assets/logo.png", meta.LogoUrl);
        Assert.Equal("Developer Tools", meta.CategoryHint);
        Assert.Equal("Freemium", meta.PricingInfo);
        Assert.Contains("coding", meta.Tags);
        Assert.Contains("https://github.com/compass/ai", meta.SocialLinks);
    }

    [Fact]
    public void BalancedMetadataValidator_RequiresDescriptionAndStripsInvalidLogo()
    {
        var validator = new BalancedMetadataValidator(new UrlNormalizer());
        var seedMissingDesc = new AcquisitionCandidateSeed(
            "https://tool.example.com", null, null, "ToolA", null, null, "javascript:alert(1)",
            null, [], null, [], AcquisitionMethod.AutomatedDiscovery);

        var missingResult = validator.Validate("https://tool.example.com", null, seedMissingDesc, null, null);
        Assert.False(missingResult.IsValid);
        Assert.Equal("MISSING_DESCRIPTION", missingResult.ErrorCode);

        var seedValid = seedMissingDesc with { Description = "Valid description." };
        var validResult = validator.Validate("https://tool.example.com", null, seedValid, 3, 1);
        Assert.True(validResult.IsValid);
        Assert.NotNull(validResult.Candidate);
        Assert.Null(validResult.Candidate!.LogoUrl);
        Assert.Equal(3, validResult.Candidate.CategoryId);
    }

    [Fact]
    public void XmlSecurityHelper_RejectsXxeAndDtd()
    {
        const string xxe = """
            <?xml version="1.0"?>
            <!DOCTYPE foo [ <!ENTITY xxe SYSTEM "file:///etc/passwd"> ]>
            <rss version="2.0"><channel><item><title>&xxe;</title></item></channel></rss>
            """;

        Assert.Throws<XmlException>(() => XmlSecurityHelper.ParseSecureXml(Encoding.UTF8.GetBytes(xxe)));
    }

    [Fact]
    public void RssAtomAndSitemapParsers_ExtractExpectedSeeds()
    {
        const string rssXml = """
            <rss version="2.0">
              <channel>
                <item>
                  <title>FeedTool</title>
                  <link>https://feedtool.example.com</link>
                  <guid>ft-1</guid>
                  <description>A tool from RSS.</description>
                  <category>Productivity</category>
                </item>
              </channel>
            </rss>
            """;
        var rssDoc = XmlSecurityHelper.ParseSecureXml(Encoding.UTF8.GetBytes(rssXml));
        var rssSeeds = RssAtomSourceAdapter.ParseFeedDocument(rssDoc, "https://feed.example.com/rss.xml", 50);

        Assert.Single(rssSeeds);
        Assert.Equal("FeedTool", rssSeeds[0].Name);
        Assert.Equal("ft-1", rssSeeds[0].ExternalReferenceId);

        const string sitemapXml = """
            <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
              <url><loc>https://site.example.com/tool-1</loc></url>
              <url><loc>https://site.example.com/tool-2</loc></url>
            </urlset>
            """;
        var sitemapDoc = XmlSecurityHelper.ParseSecureXml(Encoding.UTF8.GetBytes(sitemapXml));
        var (urls, _) = SitemapSourceAdapter.ParseSitemapDocument(sitemapDoc, 50);

        Assert.Equal(2, urls.Count);
    }

    [Fact]
    public void GitHubDatasetParser_SupportsJsonTomlAndCustomMapping()
    {
        const string json = """
            {
              "data": {
                "entries": [
                  {
                    "tool_name": "JsonMappedTool",
                    "homepage": "https://jsonmapped.example.com",
                    "summary": "Mapped from nested JSON.",
                    "uid": "jm-1"
                  }
                ]
              }
            }
            """;

        var jsonConfig = new GitHubDatasetConfig
        {
            Owner = "org",
            Repository = "ai-list",
            FilePath = "data/tools.json",
            ItemsPath = "data.entries",
            FieldMapping = new GitHubDatasetFieldMapping
            {
                Name = "tool_name",
                OfficialUrl = "homepage",
                ShortDescription = "summary",
                ExternalReferenceId = "uid",
            },
        };

        Assert.True(jsonConfig.TryValidate(out _, out var format, out _));
        var jsonResult = GitHubDatasetParser.Parse(
            Encoding.UTF8.GetBytes(json), format, jsonConfig,
            jsonConfig.BuildBlobAttributionUrl(), null, AcquisitionMethod.AutomatedDiscovery, 50);

        Assert.True(jsonResult.Succeeded);
        Assert.Single(jsonResult.Candidates);
        Assert.Equal("JsonMappedTool", jsonResult.Candidates[0].Name);
        Assert.Equal("jm-1", jsonResult.Candidates[0].ExternalReferenceId);

        const string toml = """
            [[tools]]
            name = "TomlTool"
            officialUrl = "https://tomltool.example.com"
            description = "Loaded from TOML."
            tags = ["dev", "cli"]
            """;

        var tomlConfig = new GitHubDatasetConfig
        {
            Owner = "org",
            Repository = "ai-list",
            FilePath = "tools.toml",
        };

        Assert.True(tomlConfig.TryValidate(out _, out var tomlFormat, out _));
        var tomlResult = GitHubDatasetParser.Parse(
            Encoding.UTF8.GetBytes(toml), tomlFormat, tomlConfig,
            tomlConfig.BuildBlobAttributionUrl(), "abc123", AcquisitionMethod.ExternalApi, 50);

        Assert.True(tomlResult.Succeeded);
        Assert.Single(tomlResult.Candidates);
        Assert.Equal("TomlTool", tomlResult.Candidates[0].Name);
        Assert.Contains("cli", tomlResult.Candidates[0].Tags);
    }

    [Fact]
    public void GitHubDatasetConfig_RejectsUnsafePathAndMapping()
    {
        var unsafePath = new GitHubDatasetConfig
        {
            Owner = "org",
            Repository = "repo",
            FilePath = "../secrets.json",
        };
        Assert.False(unsafePath.TryValidate(out _, out _, out _));

        var unsafeMapping = new GitHubDatasetConfig
        {
            Owner = "org",
            Repository = "repo",
            FilePath = "tools.json",
            FieldMapping = new GitHubDatasetFieldMapping { Name = "items[0].$expr" },
        };
        Assert.False(unsafeMapping.TryValidate(out _, out _, out _));
    }
}
