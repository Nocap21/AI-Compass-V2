using System.Net;
using System.Text;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using AICompass.Api.Services.Acquisition;
using AICompass.Api.Services.Acquisition.Adapters;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class HostRateLimiterAndThrottlingTests
{
    [Fact]
    public async Task WaitAsync_SerializesSameHost_AllowsDifferentHosts_AndBoundsTrackedEntries()
    {
        var limiter = new HostRateLimiter(TimeProvider.System, maxEntries: 3);

        // Same-host serialization
        var first = limiter.WaitAsync("same.example.test", TimeSpan.FromMilliseconds(120), CancellationToken.None);
        var second = limiter.WaitAsync("same.example.test", TimeSpan.FromMilliseconds(120), CancellationToken.None);
        await first;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await second;
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds >= 90, $"Expected >= 90ms delay for same host, got {sw.ElapsedMilliseconds}ms.");

        // Different hosts do not block each other when minDelay is small
        await Task.WhenAll(
            limiter.WaitAsync("a.example.test", TimeSpan.FromMilliseconds(10), CancellationToken.None),
            limiter.WaitAsync("b.example.test", TimeSpan.FromMilliseconds(10), CancellationToken.None),
            limiter.WaitAsync("c.example.test", TimeSpan.FromMilliseconds(10), CancellationToken.None));

        // Bounded entry count under many distinct hosts + concurrent pressure
        var tasks = Enumerable.Range(0, 40).Select(i =>
            limiter.WaitAsync($"host-{i % 20}.example.test", TimeSpan.FromMilliseconds(1), CancellationToken.None));
        await Task.WhenAll(tasks);

        Assert.InRange(limiter.TrackedHostCount, 1, 3);
    }

    [Fact]
    public async Task WaitAsync_Cancellation_ReleasesResourcesAndAllowsSubsequentRequests()
    {
        var limiter = new HostRateLimiter(TimeProvider.System, maxEntries: 2);
        await limiter.WaitAsync("cancel.example.test", TimeSpan.FromSeconds(5), CancellationToken.None);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            limiter.WaitAsync("cancel.example.test", TimeSpan.FromSeconds(5), cts.Token));

        // Eviction under capacity pressure still works cleanly after cancellation
        await limiter.WaitAsync("other1.example.test", TimeSpan.FromMilliseconds(1), CancellationToken.None);
        await limiter.WaitAsync("other2.example.test", TimeSpan.FromMilliseconds(1), CancellationToken.None);
        Assert.InRange(limiter.TrackedHostCount, 1, 2);
    }

    [Fact]
    public async Task SafeHttpFetcher_ThrottlesRedirectsAndAdapterRequests_WhilePreservingSsrfProtection()
    {
        var limiter = new HostRateLimiter(TimeProvider.System, maxEntries: 16);
        var transport = new StubTransport(request =>
        {
            if (request.RequestUri!.AbsolutePath == "/start")
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://public.example.test/final");
                return redirect;
            }

            if (request.RequestUri.AbsolutePath == "/sitemap.xml")
            {
                var indexXml = """
                    <?xml version="1.0" encoding="UTF-8"?>
                    <sitemapindex xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                      <sitemap><loc>https://public.example.test/child-1.xml</loc></sitemap>
                      <sitemap><loc>https://public.example.test/child-2.xml</loc></sitemap>
                    </sitemapindex>
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(indexXml, Encoding.UTF8, "application/xml"),
                };
            }

            var childXml = $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                  <url><loc>https://public.example.test/tool{request.RequestUri.AbsolutePath.Replace(".xml", "")}</loc></url>
                </urlset>
                """;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(childXml, Encoding.UTF8, "application/xml"),
            };
        });

        var options = Options.Create(new AcquisitionOptions
        {
            PerHostMinDelay = TimeSpan.FromMilliseconds(80),
            HttpRequestTimeout = TimeSpan.FromSeconds(5),
        });
        var urlNormalizer = new UrlNormalizer();
        var fetcher = new SafeHttpFetcher(
            transport,
            urlNormalizer,
            new StubSsrfValidator([IPAddress.Parse("93.184.216.34")]),
            options,
            NullLogger<SafeHttpFetcher>.Instance,
            limiter);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var redirectResult = await fetcher.FetchAsync(
            "https://public.example.test/start",
            new SafeHttpFetchRequestOptions(["application/xml", "text/html"], 1024 * 1024),
            CancellationToken.None);
        sw.Stop();

        Assert.True(redirectResult.Succeeded);
        Assert.True(sw.ElapsedMilliseconds >= 60, $"Expected redirect hop throttling >= 60ms, got {sw.ElapsedMilliseconds}ms.");

        // Multiple sitemap requests to same host are also throttled
        var adapter = new SitemapSourceAdapter(fetcher, options);
        var source = new ToolSource
        {
            Id = 1,
            Name = "Sitemap",
            SourceType = ToolSourceType.Sitemap,
            BaseUrl = "https://public.example.test/sitemap.xml",
            IsActive = true,
        };
        var job = new AcquisitionJob
        {
            Id = Guid.NewGuid(),
            SourceId = source.Id,
            JobType = AcquisitionJobType.Sitemap,
            TriggerType = AcquisitionTriggerType.Manual,
            Status = AcquisitionJobStatus.Processing,
        };

        var sitemapSw = System.Diagnostics.Stopwatch.StartNew();
        var discovery = await adapter.DiscoverAsync(job, source, CancellationToken.None);
        sitemapSw.Stop();

        Assert.True(discovery.Succeeded);
        Assert.Equal(2, discovery.Candidates.Count);
        Assert.True(sitemapSw.ElapsedMilliseconds >= 140, $"Expected >= 140ms across 3 sitemap fetches, got {sitemapSw.ElapsedMilliseconds}ms.");

        // SSRF protection still blocks private IP destinations
        var blockedFetcher = new SafeHttpFetcher(
            transport,
            urlNormalizer,
            new StubSsrfValidator([IPAddress.Loopback], throwBlocked: true),
            options,
            NullLogger<SafeHttpFetcher>.Instance,
            limiter);
        var blockedResult = await blockedFetcher.FetchAsync(
            "https://public.example.test/final",
            new SafeHttpFetchRequestOptions(["text/html"], 1024 * 1024),
            CancellationToken.None);
        Assert.False(blockedResult.Succeeded);
        Assert.Equal("SSRF_BLOCKED", blockedResult.ErrorCode);
    }

    private sealed class StubTransport(Func<HttpRequestMessage, HttpResponseMessage> handler) : ISafeHttpTransport
    {
        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }

    private sealed class StubSsrfValidator(IReadOnlyList<IPAddress> addresses, bool throwBlocked = false) : ISsrfAddressValidator
    {
        public bool IsPublicIpAddress(IPAddress address) => !throwBlocked;

        public Task<IReadOnlyList<IPAddress>> ResolveAndValidateHostAsync(string host, CancellationToken cancellationToken)
        {
            if (throwBlocked)
            {
                throw new SsrfBlockedException("Blocked test host.");
            }
            return Task.FromResult(addresses);
        }
    }
}
