using System.Net;
using System.Net.Http.Json;
using AICompass.Api.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class CsrfCorsIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task CsrfEndpoint_SetsSecureHttpOnlyStrictCookieAndAllowsCredentialedOrigin()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf");
        request.Headers.Add("Origin", IntegrationTestApplicationFactory.AllowedOrigin);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(IntegrationTestApplicationFactory.AllowedOrigin,
            response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        var attributes = ParseCookieAttributes(IntegrationTestHelpers.GetSetCookieHeader(response,
            IntegrationTestHelpers.AntiforgeryCookieName));
        Assert.True(attributes.ContainsKey("Secure"));
        Assert.True(attributes.ContainsKey("HttpOnly"));
        Assert.Equal("/api/auth", attributes["Path"]);
        Assert.Equal("Strict", attributes["SameSite"], ignoreCase: true);
    }

    [Theory]
    [InlineData("/api/auth/refresh")]
    [InlineData("/api/auth/logout")]
    public async Task CookieOperations_RejectMissingOrInvalidCsrfToken(string path)
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var csrf = await IntegrationTestHelpers.AcquireCsrfContextAsync(client);

        using var missingRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, path, csrf, "refreshToken=placeholder");
        missingRequest.Headers.Remove("X-CSRF-TOKEN");
        using var missing = await client.SendAsync(missingRequest);

        using var invalidRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, path, csrf, "refreshToken=placeholder", csrfToken: "invalid-request-token");
        using var invalid = await client.SendAsync(invalidRequest);

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Theory]
    [InlineData("/api/auth/refresh")]
    [InlineData("/api/auth/logout")]
    public async Task CookieOperations_RejectMissingOrDisallowedOrigin(string path)
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var csrf = await IntegrationTestHelpers.AcquireCsrfContextAsync(client);

        using var missingRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, path, csrf, "refreshToken=placeholder", origin: "");
        using var missing = await client.SendAsync(missingRequest);
        using var disallowedRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, path, csrf, "refreshToken=placeholder", origin: "https://attacker.invalid");
        using var disallowed = await client.SendAsync(disallowedRequest);

        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, disallowed.StatusCode);
    }

    [Fact]
    public async Task CsrfEndpoint_DoesNotGrantCorsAccessToDisallowedOrigin()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf");
        request.Headers.Add("Origin", "https://attacker.invalid");
        using var response = await client.SendAsync(request);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Theory]
    [InlineData("/api/auth/refresh")]
    [InlineData("/api/auth/logout")]
    public async Task CorsPreflight_AllowsConfiguredCredentialedCookieOperation(string path)
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        using var request = CreateCookieOperationPreflight(path, IntegrationTestApplicationFactory.AllowedOrigin);
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(IntegrationTestApplicationFactory.AllowedOrigin,
            response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Equal("true", response.Headers.GetValues("Access-Control-Allow-Credentials").Single());
        Assert.Contains(GetCommaSeparatedValues(response, "Access-Control-Allow-Methods"),
            value => string.Equals(value, "POST", StringComparison.OrdinalIgnoreCase));
        var allowedHeaders = GetCommaSeparatedValues(response, "Access-Control-Allow-Headers");
        Assert.Contains(allowedHeaders,
            value => string.Equals(value, "x-csrf-token", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("/api/auth/refresh")]
    [InlineData("/api/auth/logout")]
    public async Task CorsPreflight_DoesNotGrantConfiguredHeadersToDisallowedOrigin(string path)
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        using var request = CreateCookieOperationPreflight(path, "https://attacker.invalid");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Methods"));
        Assert.False(response.Headers.Contains("Access-Control-Allow-Headers"));
    }

    [Fact]
    public async Task SecurityHeaders_NonDevelopmentPipelineSetsBaselineHeadersAndHsts()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        request.Headers.Host = "app.example.com";
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("strict-origin-when-cross-origin", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Contains("max-age=", Assert.Single(response.Headers.GetValues("Strict-Transport-Security")),
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SecurityHeaders_UnhandledExceptionReturns500WithBaselineHeadersAndHsts()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var throwingFactory = new IntegrationTestApplicationFactory(
            fixture.Database,
            configureTestServices: services =>
            {
                services.RemoveAll<ILoginCredentialValidationService>();
                services.AddScoped<ILoginCredentialValidationService, ThrowingLoginCredentialValidator>();
            });
        throwingFactory.StartHostWithIsolatedConfiguration();

        using var client = new HttpClient(throwingFactory.Server.CreateHandler(), disposeHandler: true)
        {
            BaseAddress = new Uri("https://localhost"),
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { Email = "error-check@example.invalid", Password = "Test!Password123" }),
        };
        request.Headers.Host = "app.example.com";
        request.Headers.Add("Origin", IntegrationTestApplicationFactory.AllowedOrigin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("strict-origin-when-cross-origin", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        Assert.Equal("frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Contains("max-age=", Assert.Single(response.Headers.GetValues("Strict-Transport-Security")),
            StringComparison.OrdinalIgnoreCase);
    }

    private sealed class ThrowingLoginCredentialValidator : ILoginCredentialValidationService
    {
        public Task<LoginCredentialValidationResult> ValidateAsync(string? email, string? password) =>
            throw new InvalidOperationException("Simulated unhandled failure for security header verification.");
    }

    private static HttpRequestMessage CreateCookieOperationPreflight(string path, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "x-csrf-token");
        return request;
    }

    private static string[] GetCommaSeparatedValues(HttpResponseMessage response, string headerName) =>
        response.Headers.GetValues(headerName)
            .SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            .ToArray();

    private static Dictionary<string, string?> ParseCookieAttributes(string cookiePair)
    {
        var parts = cookiePair.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Skip(1)
            .Select(part => part.Split('=', 2, StringSplitOptions.TrimEntries))
            .ToDictionary(values => values[0], values => values.Length == 1 ? null : values[1], StringComparer.OrdinalIgnoreCase);
    }
}
