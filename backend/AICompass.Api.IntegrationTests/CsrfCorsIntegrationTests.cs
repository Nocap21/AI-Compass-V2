using System.Net;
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
