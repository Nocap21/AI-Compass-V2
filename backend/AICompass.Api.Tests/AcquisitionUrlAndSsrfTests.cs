using System.Net;
using System.Text;
using AICompass.Api.Services.Acquisition;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class AcquisitionUrlAndSsrfTests
{
    private sealed class StubDnsResolver(Func<string, IPAddress[]> resolver) : IDnsResolver
    {
        public Task<IPAddress[]> ResolveHostAddressesAsync(string host, CancellationToken cancellationToken) =>
            Task.FromResult(resolver(host));
    }

    private sealed class StubHttpTransport(Func<HttpRequestMessage, HttpResponseMessage> handler) : ISafeHttpTransport
    {
        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }

    [Theory]
    [InlineData("HTTPS://Example.COM:443/tools/?utm_source=x&keep=1#frag", "https://example.com/tools?keep=1")]
    [InlineData("http://example.com:80/", "http://example.com/")]
    [InlineData("https://example.com/path/?ref=ph&fbclid=123", "https://example.com/path")]
    public void UrlNormalizer_NormalizesValidPublicUrls(string input, string expected)
    {
        var normalizer = new UrlNormalizer();
        var ok = normalizer.TryNormalizePublicHttpUrl(input, out var normalized, out var errorCode);

        Assert.True(ok);
        Assert.Null(errorCode);
        Assert.Equal(expected, normalized);
    }

    [Theory]
    [InlineData("javascript:alert(1)", "UNSUPPORTED_SCHEME")]
    [InlineData("file:///etc/passwd", "UNSUPPORTED_SCHEME")]
    [InlineData("ftp://example.com/file", "UNSUPPORTED_SCHEME")]
    [InlineData("https://user:pass@example.com/tool", "EMBEDDED_CREDENTIALS_NOT_ALLOWED")]
    [InlineData("not-a-url", "INVALID_URL")]
    [InlineData("", "INVALID_URL")]
    public void UrlNormalizer_RejectsUnsafeOrInvalidUrls(string input, string expectedError)
    {
        var normalizer = new UrlNormalizer();
        var ok = normalizer.TryNormalizePublicHttpUrl(input, out _, out var errorCode);

        Assert.False(ok);
        Assert.Equal(expectedError, errorCode);
    }

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.0.0.1", false)]
    [InlineData("172.16.5.4", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fc00::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("::ffff:169.254.169.254", false)]
    [InlineData("93.184.216.34", true)]
    [InlineData("2606:2800:220:1:248:1893:25c8:1946", true)]
    public void SsrfAddressValidator_ValidatesIpRanges(string ipString, bool expectedPublic)
    {
        var validator = new SsrfAddressValidator(new StubDnsResolver(_ => []));
        var ip = IPAddress.Parse(ipString);

        Assert.Equal(expectedPublic, validator.IsPublicIpAddress(ip));
    }

    [Fact]
    public async Task SsrfAddressValidator_RejectsMixedPublicAndPrivateDnsResults()
    {
        var validator = new SsrfAddressValidator(new StubDnsResolver(_ =>
            [IPAddress.Parse("93.184.216.34"), IPAddress.Parse("10.0.0.5")]));

        await Assert.ThrowsAsync<SsrfBlockedException>(() =>
            validator.ResolveAndValidateHostAsync("rebind.example.com", CancellationToken.None));
    }

    [Fact]
    public async Task SafeHttpFetcher_BlocksRedirectToCloudMetadata()
    {
        var dns = new StubDnsResolver(host => host == "public.example.com"
            ? [IPAddress.Parse("93.184.216.34")]
            : [IPAddress.Parse("169.254.169.254")]);
        var validator = new SsrfAddressValidator(dns);
        var transport = new StubHttpTransport(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri("http://169.254.169.254/latest/meta-data/");
            return response;
        });

        var fetcher = new SafeHttpFetcher(
            transport,
            new UrlNormalizer(),
            validator,
            Options.Create(new AcquisitionOptions()),
            NullLogger<SafeHttpFetcher>.Instance);

        var result = await fetcher.FetchAsync(
            "https://public.example.com/tool",
            new SafeHttpFetchRequestOptions(["text/html"], 1024 * 1024),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("SSRF_BLOCKED", result.ErrorCode);
    }

    [Fact]
    public async Task SafeHttpFetcher_RejectsOversizedStreamingResponse()
    {
        var dns = new StubDnsResolver(_ => [IPAddress.Parse("93.184.216.34")]);
        var validator = new SsrfAddressValidator(dns);
        var largeBody = new string('a', 4096);
        var transport = new StubHttpTransport(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(largeBody, Encoding.UTF8, "text/html"),
        });

        var fetcher = new SafeHttpFetcher(
            transport,
            new UrlNormalizer(),
            validator,
            Options.Create(new AcquisitionOptions()),
            NullLogger<SafeHttpFetcher>.Instance);

        var result = await fetcher.FetchAsync(
            "https://public.example.com/large",
            new SafeHttpFetchRequestOptions(["text/html"], 1024),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("RESPONSE_TOO_LARGE", result.ErrorCode);
    }

    [Fact]
    public async Task SafeHttpFetcher_RejectsTooManyRedirects()
    {
        var dns = new StubDnsResolver(_ => [IPAddress.Parse("93.184.216.34")]);
        var validator = new SsrfAddressValidator(dns);
        var transport = new StubHttpTransport(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
            response.Headers.Location = new Uri("https://public.example.com/loop");
            return response;
        });

        var fetcher = new SafeHttpFetcher(
            transport,
            new UrlNormalizer(),
            validator,
            Options.Create(new AcquisitionOptions { MaxRedirects = 2 }),
            NullLogger<SafeHttpFetcher>.Instance);

        var result = await fetcher.FetchAsync(
            "https://public.example.com/start",
            new SafeHttpFetchRequestOptions(["text/html"], 1024 * 1024),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("TOO_MANY_REDIRECTS", result.ErrorCode);
    }

    [Fact]
    public async Task SafeHttpFetcher_RetainsBearerTokenOnSameOriginRedirect()
    {
        var dns = new StubDnsResolver(_ => [IPAddress.Parse("93.184.216.34")]);
        var validator = new SsrfAddressValidator(dns);
        var observedAuthHeaders = new List<string?>();
        var hop = 0;
        var transport = new StubHttpTransport(request =>
        {
            observedAuthHeaders.Add(request.Headers.Authorization?.ToString());
            hop++;
            if (hop == 1)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://public.example.com/dataset-v2");
                return redirect;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
        });

        var fetcher = new SafeHttpFetcher(
            transport,
            new UrlNormalizer(),
            validator,
            Options.Create(new AcquisitionOptions()),
            NullLogger<SafeHttpFetcher>.Instance);

        var result = await fetcher.FetchAsync(
            "https://public.example.com/dataset",
            new SafeHttpFetchRequestOptions(["application/json"], 1024 * 1024, BearerToken: "test-only-token"),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(["Bearer test-only-token", "Bearer test-only-token"], observedAuthHeaders);
    }

    [Theory]
    [InlineData("https://cdn.other.example/dataset")]
    [InlineData("http://public.example.com/dataset")]
    [InlineData("https://public.example.com:8443/dataset")]
    public async Task SafeHttpFetcher_StripsBearerTokenOnCrossOriginRedirect(string redirectTarget)
    {
        var dns = new StubDnsResolver(_ => [IPAddress.Parse("93.184.216.34")]);
        var validator = new SsrfAddressValidator(dns);
        var observedRequests = new List<(string Url, string? Auth)>();
        var hop = 0;
        var transport = new StubHttpTransport(request =>
        {
            observedRequests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString()));
            hop++;
            if (hop == 1)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri(redirectTarget);
                return redirect;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
        });

        var fetcher = new SafeHttpFetcher(
            transport,
            new UrlNormalizer(),
            validator,
            Options.Create(new AcquisitionOptions()),
            NullLogger<SafeHttpFetcher>.Instance);

        var result = await fetcher.FetchAsync(
            "https://public.example.com/dataset",
            new SafeHttpFetchRequestOptions(["application/json"], 1024 * 1024, BearerToken: "test-only-token"),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(2, observedRequests.Count);
        Assert.Equal("Bearer test-only-token", observedRequests[0].Auth);
        Assert.Null(observedRequests[1].Auth);
    }

    [Fact]
    public async Task SafeHttpFetcher_NeverRestoresBearerTokenAfterCrossOriginRedirectBackToOriginalOrigin()
    {
        var dns = new StubDnsResolver(_ => [IPAddress.Parse("93.184.216.34")]);
        var validator = new SsrfAddressValidator(dns);
        var observedRequests = new List<(string Host, string? Auth)>();
        var hop = 0;
        var transport = new StubHttpTransport(request =>
        {
            observedRequests.Add((request.RequestUri!.IdnHost, request.Headers.Authorization?.ToString()));
            hop++;
            if (hop == 1)
            {
                var redirect = new HttpResponseMessage(HttpStatusCode.Found);
                redirect.Headers.Location = new Uri("https://bounce.other.example/step");
                return redirect;
            }

            if (hop == 2)
            {
                var redirectBack = new HttpResponseMessage(HttpStatusCode.Found);
                redirectBack.Headers.Location = new Uri("https://public.example.com/final");
                return redirectBack;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}", Encoding.UTF8, "application/json"),
            };
        });

        var fetcher = new SafeHttpFetcher(
            transport,
            new UrlNormalizer(),
            validator,
            Options.Create(new AcquisitionOptions()),
            NullLogger<SafeHttpFetcher>.Instance);

        var result = await fetcher.FetchAsync(
            "https://public.example.com/start",
            new SafeHttpFetchRequestOptions(["application/json"], 1024 * 1024, BearerToken: "test-only-token"),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(3, observedRequests.Count);
        Assert.Equal(("public.example.com", "Bearer test-only-token"), observedRequests[0]);
        Assert.Equal(("bounce.other.example", (string?)null), observedRequests[1]);
        Assert.Equal(("public.example.com", (string?)null), observedRequests[2]);
    }

    [Fact]
    public async Task SafeHttpFetcher_StreamHttpRequestException_ReturnsTransientNetworkError()
    {
        var dns = new StubDnsResolver(_ => [IPAddress.Parse("93.184.216.34")]);
        var validator = new SsrfAddressValidator(dns);
        var transport = new StubHttpTransport(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ThrowingHttpContent(new HttpRequestException("Connection reset")),
        });

        var fetcher = new SafeHttpFetcher(
            transport,
            new UrlNormalizer(),
            validator,
            Options.Create(new AcquisitionOptions()),
            NullLogger<SafeHttpFetcher>.Instance);

        var result = await fetcher.FetchAsync(
            "https://public.example.com/tool",
            new SafeHttpFetchRequestOptions(["text/html"], 1024 * 1024),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("NETWORK_ERROR", result.ErrorCode);
        Assert.True(result.IsTransientFailure);
    }

    [Fact]
    public async Task SafeHttpFetcher_Timeout_ReturnsTransientTimeoutFailure()
    {
        var dns = new StubDnsResolver(_ => [IPAddress.Parse("93.184.216.34")]);
        var validator = new SsrfAddressValidator(dns);
        var transport = new AsyncStubHttpTransport(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var fetcher = new SafeHttpFetcher(
            transport,
            new UrlNormalizer(),
            validator,
            Options.Create(new AcquisitionOptions { HttpRequestTimeout = TimeSpan.FromMilliseconds(30) }),
            NullLogger<SafeHttpFetcher>.Instance);

        var result = await fetcher.FetchAsync(
            "https://public.example.com/slow",
            new SafeHttpFetchRequestOptions(["text/html"], 1024 * 1024),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("TIMEOUT", result.ErrorCode);
        Assert.True(result.IsTransientFailure);
    }

    [Fact]
    public async Task SafeHttpFetcher_CallerCancellation_PropagatesOperationCanceledException()
    {
        var dns = new StubDnsResolver(_ => [IPAddress.Parse("93.184.216.34")]);
        var validator = new SsrfAddressValidator(dns);
        using var cts = new CancellationTokenSource();
        var transport = new AsyncStubHttpTransport(async (_, token) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var fetcher = new SafeHttpFetcher(
            transport,
            new UrlNormalizer(),
            validator,
            Options.Create(new AcquisitionOptions { HttpRequestTimeout = TimeSpan.FromSeconds(30) }),
            NullLogger<SafeHttpFetcher>.Instance);

        cts.CancelAfter(25);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fetcher.FetchAsync(
                "https://public.example.com/cancel",
                new SafeHttpFetchRequestOptions(["text/html"], 1024 * 1024),
                cts.Token));
    }

    [Fact]
    public async Task SsrfAddressValidator_DnsSocketException_ThrowsSsrfBlockedException()
    {
        var dns = new StubDnsResolver(_ => throw new System.Net.Sockets.SocketException());
        var validator = new SsrfAddressValidator(dns);

        await Assert.ThrowsAsync<SsrfBlockedException>(() =>
            validator.ResolveAndValidateHostAsync("unresolved.example.test", CancellationToken.None));
    }

    [Theory]
    [InlineData("https://public.example.com/tool?%ZZ=1")]
    [InlineData("https://public.example.com/tool?foo%=bar")]
    public void UrlNormalizer_MalformedPercentEncodedQueryKey_DoesNotThrow(string rawUrl)
    {
        var normalizer = new UrlNormalizer();

        var ok = normalizer.TryNormalizePublicHttpUrl(rawUrl, out var normalized, out var errorCode);

        Assert.True(ok);
        Assert.Contains("%25", normalized);
        Assert.Null(errorCode);
    }

    [Fact]
    public async Task SafeHttpFetcher_MalformedRelativeRedirectLocation_ReturnsControlledFailure()
    {
        var dns = new StubDnsResolver(_ => [IPAddress.Parse("93.184.216.34")]);
        var validator = new SsrfAddressValidator(dns);
        var transport = new StubHttpTransport(_ =>
        {
            var redirect = new HttpResponseMessage(HttpStatusCode.Found);
            redirect.Headers.Location = new Uri("///:invalid", UriKind.Relative);
            return redirect;
        });

        var fetcher = new SafeHttpFetcher(
            transport,
            new UrlNormalizer(),
            validator,
            Options.Create(new AcquisitionOptions()),
            NullLogger<SafeHttpFetcher>.Instance);

        var result = await fetcher.FetchAsync(
            "https://public.example.com/start",
            new SafeHttpFetchRequestOptions(["text/html"], 1024 * 1024),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.True(result.ErrorCode is "INVALID_REDIRECT" or "INVALID_URL");
        Assert.False(result.IsTransientFailure);
    }

    private sealed class AsyncStubHttpTransport(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : ISafeHttpTransport
    {
        public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private sealed class ThrowingHttpContent : HttpContent
    {
        private readonly Exception exception;

        public ThrowingHttpContent(Exception exception)
        {
            this.exception = exception;
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/html");
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            Task.FromException(exception);

        protected override Task<Stream> CreateContentReadStreamAsync() =>
            Task.FromException<Stream>(exception);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
