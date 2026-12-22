using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class LoginIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task Login_UnknownEmailAndWrongPasswordReturnSameGenericFailure()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var user = await helpers.CreateUserAsync("User");

        using var unknown = await PostLoginAsync(client, $"unknown-{Guid.NewGuid():N}@integration.test", IntegrationTestHelpers.CreateValidPassword());
        using var wrong = await PostLoginAsync(client, user.Email!, IntegrationTestHelpers.CreateValidPassword());

        Assert.Equal(HttpStatusCode.Unauthorized, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        var unknownProblem = await unknown.Content.ReadFromJsonAsync<ProblemBody>();
        var wrongProblem = await wrong.Content.ReadFromJsonAsync<ProblemBody>();
        Assert.NotNull(unknownProblem);
        Assert.NotNull(wrongProblem);
        Assert.Equal(unknownProblem.Title, wrongProblem.Title);
        Assert.Equal(unknownProblem.Detail, wrongProblem.Detail);
        Assert.Equal("Invalid credentials", unknownProblem.Title);
        Assert.Empty(await helpers.GetRefreshTokenSnapshotsAsync(user.Id));
    }

    [Fact]
    public async Task Login_FiveFailedAttemptsLockAccountForConfiguredWindowWithoutCreatingSession()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var password = IntegrationTestHelpers.CreateValidPassword();
        var user = await helpers.CreateUserWithPasswordAsync(password, "User");
        var initialRefreshTokenCount = (await helpers.GetRefreshTokenSnapshotsAsync(user.Id)).Count;

        for (var attempt = 0; attempt < 4; attempt++)
        {
            using var failed = await PostLoginAsync(client, user.Email!, IntegrationTestHelpers.CreateValidPassword());
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
            Assert.Equal(initialRefreshTokenCount, (await helpers.GetRefreshTokenSnapshotsAsync(user.Id)).Count);
        }

        Assert.Null(await helpers.GetUserLockoutEndAsync(user.Id));
        using (var correctAfterFourFailures = await PostLoginAsync(client, user.Email!, password))
            Assert.Equal(HttpStatusCode.OK, correctAfterFourFailures.StatusCode);

        // A successful Identity sign-in resets the failed-attempt counter. Start a fresh
        // consecutive-failure streak to verify the configured fifth-attempt threshold.
        var refreshTokenCountAfterSuccess = (await helpers.GetRefreshTokenSnapshotsAsync(user.Id)).Count;
        Assert.Equal(initialRefreshTokenCount + 1, refreshTokenCountAfterSuccess);
        for (var attempt = 0; attempt < 4; attempt++)
        {
            using var failed = await PostLoginAsync(client, user.Email!, IntegrationTestHelpers.CreateValidPassword());
            Assert.Equal(HttpStatusCode.Unauthorized, failed.StatusCode);
            Assert.Equal(refreshTokenCountAfterSuccess, (await helpers.GetRefreshTokenSnapshotsAsync(user.Id)).Count);
        }
        Assert.Null(await helpers.GetUserLockoutEndAsync(user.Id));

        var fifthAttemptStartedAt = DateTimeOffset.UtcNow;
        using (var fifthFailure = await PostLoginAsync(client, user.Email!, IntegrationTestHelpers.CreateValidPassword()))
            Assert.Equal(HttpStatusCode.Unauthorized, fifthFailure.StatusCode);
        Assert.Equal(refreshTokenCountAfterSuccess, (await helpers.GetRefreshTokenSnapshotsAsync(user.Id)).Count);

        var lockoutEnd = await helpers.GetUserLockoutEndAsync(user.Id);
        Assert.NotNull(lockoutEnd);
        Assert.InRange(lockoutEnd.Value,
            fifthAttemptStartedAt.AddMinutes(14).AddSeconds(30),
            fifthAttemptStartedAt.AddMinutes(15).AddSeconds(30));

        using var locked = await PostLoginAsync(client, user.Email!, password);
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal(refreshTokenCountAfterSuccess, (await helpers.GetRefreshTokenSnapshotsAsync(user.Id)).Count);
    }

    private static Task<HttpResponseMessage> PostLoginAsync(HttpClient client, string email, string password)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { Email = email, Password = password }),
        };
        request.Headers.Add("Origin", IntegrationTestApplicationFactory.AllowedOrigin);
        return client.SendAsync(request);
    }

    private sealed record ProblemBody(string? Title, string? Detail);
}
