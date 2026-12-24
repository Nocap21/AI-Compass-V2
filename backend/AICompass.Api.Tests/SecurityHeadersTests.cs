using AICompass.Api.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class SecurityHeadersTests
{
    [Fact]
    public async Task SecurityHeaders_NonDevelopmentAppliesBaselineHeadersAndHstsOnHttpsNonLoopbackHost()
    {
        var headers = await InvokePipelineAsync(Environments.Production, "https", "app.example.com");

        Assert.Equal("nosniff", headers["X-Content-Type-Options"].ToString());
        Assert.Equal("DENY", headers["X-Frame-Options"].ToString());
        Assert.Equal("strict-origin-when-cross-origin", headers["Referrer-Policy"].ToString());
        Assert.Equal("frame-ancestors 'none'", headers["Content-Security-Policy"].ToString());
        Assert.Contains("max-age=", headers["Strict-Transport-Security"].ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SecurityHeaders_DevelopmentAppliesBaselineHeadersWithoutHsts()
    {
        var headers = await InvokePipelineAsync(Environments.Development, "https", "app.example.com");

        Assert.Equal("nosniff", headers["X-Content-Type-Options"].ToString());
        Assert.Equal("DENY", headers["X-Frame-Options"].ToString());
        Assert.Equal("strict-origin-when-cross-origin", headers["Referrer-Policy"].ToString());
        Assert.Equal("frame-ancestors 'none'", headers["Content-Security-Policy"].ToString());
        Assert.False(headers.ContainsKey("Strict-Transport-Security"));
    }

    private static async Task<IHeaderDictionary> InvokePipelineAsync(
        string environmentName,
        string scheme,
        string host)
    {
        var services = new ServiceCollection()
            .AddLogging()
            .AddHsts(_ => { })
            .BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        app.UseApplicationSecurityHeaders(new TestEnvironment { EnvironmentName = environmentName });
        app.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });

        var responseFeature = new RecordingHttpResponseFeature();
        var features = new FeatureCollection();
        features.Set<IHttpRequestFeature>(new HttpRequestFeature
        {
            Scheme = scheme,
            Method = HttpMethods.Get,
            Path = "/api/health",
        });
        features.Set<IHttpResponseFeature>(responseFeature);
        features.Set<IHttpResponseBodyFeature>(new StreamResponseBodyFeature(Stream.Null));

        var context = new DefaultHttpContext(features);
        context.Request.Host = new HostString(host);

        await app.Build().Invoke(context);
        await responseFeature.FireOnStartingAsync();
        return context.Response.Headers;
    }

    private sealed class RecordingHttpResponseFeature : IHttpResponseFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> callbacks = [];

        public int StatusCode { get; set; } = StatusCodes.Status200OK;
        public string? ReasonPhrase { get; set; }
        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
        public Stream Body { get; set; } = Stream.Null;
        public bool HasStarted { get; private set; }

        public void OnStarting(Func<object, Task> callback, object state) => callbacks.Add((callback, state));
        public void OnCompleted(Func<object, Task> callback, object state) { }

        public async Task FireOnStartingAsync()
        {
            HasStarted = true;
            foreach (var (callback, state) in callbacks)
            {
                await callback(state);
            }
        }
    }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "AICompass.Api";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
