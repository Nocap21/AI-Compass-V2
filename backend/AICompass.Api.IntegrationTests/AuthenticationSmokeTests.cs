using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AICompass.Api.Authorization;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class AuthenticationSmokeTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task Login_AuthenticatesThroughHttpPipelineAndSqlServerIdentity()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();
        var password = IntegrationTestHelpers.CreateValidPassword();
        var user = await helpers.CreateUserWithPasswordAsync(password, "User");

        using var client = helpers.CreateHttpsCookieClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { Email = user.Email, Password = password }),
        };
        request.Headers.Add("Origin", IntegrationTestApplicationFactory.AllowedOrigin);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var cookieHeaders));
        var refreshCookieHeaders = cookieHeaders!
            .Where(value => value.StartsWith("refreshToken=", StringComparison.Ordinal))
            .ToArray();
        Assert.Single(refreshCookieHeaders);
        var cookieParts = refreshCookieHeaders[0].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var cookieAttributes = cookieParts.Skip(1)
            .Select(part => part.Split('=', 2, StringSplitOptions.TrimEntries))
            .ToDictionary(parts => parts[0], parts => parts.Length == 1 ? null : parts[1], StringComparer.OrdinalIgnoreCase);
        Assert.True(cookieAttributes.ContainsKey("Secure"));
        Assert.True(cookieAttributes.ContainsKey("HttpOnly"));
        Assert.True(cookieAttributes.TryGetValue("Path", out var cookiePath));
        Assert.Equal("/api/auth", cookiePath);
        Assert.True(cookieAttributes.TryGetValue("SameSite", out var sameSite));
        Assert.Equal("Lax", sameSite, ignoreCase: true);

        using var responseJson = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(ContainsRefreshTokenField(responseJson.RootElement));
        var payload = responseJson.RootElement.Deserialize<LoginPayload>(
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(payload);
        Assert.False(string.IsNullOrWhiteSpace(payload.AccessToken));
        Assert.Equal(user.Id, payload.User.Id);
        Assert.Equal(user.FullName, payload.User.FullName);
        Assert.Equal(user.Email, payload.User.Email);
        Assert.Equal([ApplicationRoles.User], payload.User.Roles);
    }

    private static bool ContainsRefreshTokenField(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().Any(property =>
            IsRefreshTokenField(property.Name) || ContainsRefreshTokenField(property.Value)),
        JsonValueKind.Array => element.EnumerateArray().Any(ContainsRefreshTokenField),
        _ => false,
    };

    private static bool IsRefreshTokenField(string name) =>
        string.Equals(new string(name.Where(char.IsLetterOrDigit).ToArray()), "refreshtoken", StringComparison.OrdinalIgnoreCase);

    private sealed record LoginPayload(string AccessToken, LoginUserPayload User);
    private sealed record LoginUserPayload(string Id, string FullName, string Email, IReadOnlyList<string> Roles);
}
