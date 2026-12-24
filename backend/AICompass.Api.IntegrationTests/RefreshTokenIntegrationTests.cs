using System.Net;
using System.Net.Http.Json;
using System.Globalization;
using AICompass.Api.Models;
using AICompass.Api.Services.RefreshTokens;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class RefreshTokenIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task Refresh_RotatesTokenAndReuseRevokesOnlyItsFamily()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var clientA = helpers.CreateStatelessHttpsClient();
        using var clientB = helpers.CreateStatelessHttpsClient();
        var password = IntegrationTestHelpers.CreateValidPassword();
        var user = await helpers.CreateUserWithPasswordAsync(password, "User");
        var sessionA = await LoginForSessionAsync(helpers, clientA, user.Email!, password, user.Id);
        var sessionB = await LoginForSessionAsync(helpers, clientB, user.Email!, password, user.Id);
        var csrfA = await IntegrationTestHelpers.AcquireCsrfContextAsync(clientA);
        var csrfB = await IntegrationTestHelpers.AcquireCsrfContextAsync(clientB);
        var initialTokens = await helpers.GetRefreshTokenSnapshotsAsync(user.Id);
        var familyA = Assert.Single(initialTokens, token => token.FamilyId != sessionB.FamilyId);
        var familyB = sessionB.FamilyId;
        Assert.NotEqual(familyA.FamilyId, familyB);

        using var firstRotationRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfA, sessionA.RefreshCookiePair);
        using var firstRotation = await clientA.SendAsync(firstRotationRequest);
        Assert.Equal(HttpStatusCode.OK, firstRotation.StatusCode);
        var rotatedCookie = IntegrationTestHelpers.GetCookiePair(firstRotation, IntegrationTestHelpers.RefreshCookieName);
        Assert.False(SameCookieValue(sessionA.RefreshCookiePair, rotatedCookie));
        var rotationBody = await firstRotation.Content.ReadFromJsonAsync<LoginBody>();
        Assert.NotNull(rotationBody);
        Assert.False(string.IsNullOrWhiteSpace(rotationBody.AccessToken));

        // Replay the consumed predecessor. Reuse detection should revoke A's active successor.
        using var replayRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfA, sessionA.RefreshCookiePair);
        using var replay = await clientA.SendAsync(replayRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);

        var afterReuse = await helpers.GetRefreshTokenSnapshotsAsync(user.Id);
        var stateA = afterReuse.Where(token => token.FamilyId == familyA.FamilyId).ToArray();
        Assert.Contains(stateA, token => token.RevokedAt is not null && token.RevocationReason == "RefreshTokenReuse");
        Assert.Contains(afterReuse, token => token.FamilyId == familyB && token.RevokedAt is null);

        using var familyARequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfA, rotatedCookie);
        using var revokedFamilyResponse = await clientA.SendAsync(familyARequest);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedFamilyResponse.StatusCode);

        using var familyBRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfB, sessionB.RefreshCookiePair);
        using var unaffectedFamilyResponse = await clientB.SendAsync(familyBRequest);
        Assert.Equal(HttpStatusCode.OK, unaffectedFamilyResponse.StatusCode);
    }

    [Fact]
    public async Task Refresh_ExpiredAndMalformedCredentialsReturnGenericUnauthorized()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var user = await helpers.CreateUserAsync("User");
        var expiredToken = await helpers.SeedExpiredRefreshTokenAsync(user);
        var csrf = await IntegrationTestHelpers.AcquireCsrfContextAsync(client);

        using var malformedRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrf, "refreshToken=malformed");
        using var malformed = await client.SendAsync(malformedRequest);
        using var expiredRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrf, "refreshToken=" + expiredToken);
        using var expired = await client.SendAsync(expiredRequest);

        Assert.Equal(HttpStatusCode.Unauthorized, malformed.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        var malformedProblem = await malformed.Content.ReadFromJsonAsync<ProblemBody>();
        var expiredProblem = await expired.Content.ReadFromJsonAsync<ProblemBody>();
        Assert.NotNull(malformedProblem);
        Assert.NotNull(expiredProblem);
        Assert.Equal("Invalid session", malformedProblem.Title);
        Assert.Equal(malformedProblem.Title, expiredProblem.Title);
        Assert.Equal(malformedProblem.Detail, expiredProblem.Detail);
    }

    [Fact]
    public async Task Refresh_SimultaneousRequestsPreserveSingleActiveSuccessorAndStrictReplayBehavior()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var clientA = helpers.CreateStatelessHttpsClient();
        using var clientA2 = helpers.CreateStatelessHttpsClient();
        using var clientB = helpers.CreateStatelessHttpsClient();
        var password = IntegrationTestHelpers.CreateValidPassword();
        var user = await helpers.CreateUserWithPasswordAsync(password, "User");
        var sessionA = await LoginForSessionAsync(helpers, clientA, user.Email!, password, user.Id);
        var sessionB = await LoginForSessionAsync(helpers, clientB, user.Email!, password, user.Id);
        var csrfA = await IntegrationTestHelpers.AcquireCsrfContextAsync(clientA);
        var csrfA2 = await IntegrationTestHelpers.AcquireCsrfContextAsync(clientA2);
        var csrfB = await IntegrationTestHelpers.AcquireCsrfContextAsync(clientB);
        var originalA = Assert.Single(await helpers.GetRefreshTokenSnapshotsAsync(user.Id), token =>
            token.FamilyId == sessionA.FamilyId && token.ConsumedAt is null && token.RevokedAt is null);

        using var requestA = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfA, sessionA.RefreshCookiePair);
        using var requestA2 = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfA2, sessionA.RefreshCookiePair);
        var responses = await SendConcurrentlyAsync(clientA, requestA, clientA2, requestA2);
        using var responseA = responses[0];
        using var responseA2 = responses[1];
        var statuses = new[] { responseA.StatusCode, responseA2.StatusCode };

        Assert.All(statuses, status => Assert.Contains(status, new[]
        {
            HttpStatusCode.OK,
            HttpStatusCode.Unauthorized,
            HttpStatusCode.ServiceUnavailable,
        }));
        Assert.True(statuses.Count(status => status == HttpStatusCode.OK) <= 1);
        Assert.Contains(HttpStatusCode.OK, statuses);

        var afterRace = await helpers.GetRefreshTokenSnapshotsAsync(user.Id);
        var familyA = afterRace.Where(token => token.FamilyId == sessionA.FamilyId).ToArray();
        Assert.Equal(2, familyA.Length);
        var activeA = familyA.Where(token => token.ConsumedAt is null && token.RevokedAt is null).ToArray();
        Assert.InRange(activeA.Length, 0, 1);
        var predecessorA = Assert.Single(familyA, token => token.Id == originalA.Id);
        Assert.NotNull(predecessorA.ConsumedAt);
        Assert.NotNull(predecessorA.ReplacedByTokenId);
        Assert.Contains(familyA, token => token.Id == predecessorA.ReplacedByTokenId);
        if (statuses.Contains(HttpStatusCode.Unauthorized))
        {
            Assert.Empty(activeA);
            Assert.Contains(familyA, token => token.RevokedAt is not null &&
                token.RevocationReason == "RefreshTokenReuse");
        }

        var familyB = Assert.Single(afterRace.Where(token => token.FamilyId == sessionB.FamilyId));
        Assert.Null(familyB.RevokedAt);
        using var independentFamilyRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfB, sessionB.RefreshCookiePair);
        using var independentFamilyResponse = await clientB.SendAsync(independentFamilyRequest);
        Assert.Equal(HttpStatusCode.OK, independentFamilyResponse.StatusCode);
    }

    [Fact]
    public async Task Logout_ConcurrentWithRefreshLeavesOnlyTargetFamilyRevoked()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var refreshClient = helpers.CreateStatelessHttpsClient();
        using var logoutClient = helpers.CreateStatelessHttpsClient();
        using var independentClient = helpers.CreateStatelessHttpsClient();
        var password = IntegrationTestHelpers.CreateValidPassword();
        var user = await helpers.CreateUserWithPasswordAsync(password, "User");
        var sessionA = await LoginForSessionAsync(helpers, refreshClient, user.Email!, password, user.Id);
        var sessionB = await LoginForSessionAsync(helpers, independentClient, user.Email!, password, user.Id);
        var refreshCsrf = await IntegrationTestHelpers.AcquireCsrfContextAsync(refreshClient);
        var logoutCsrf = await IntegrationTestHelpers.AcquireCsrfContextAsync(logoutClient);
        var independentCsrf = await IntegrationTestHelpers.AcquireCsrfContextAsync(independentClient);

        using var refreshRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", refreshCsrf, sessionA.RefreshCookiePair);
        using var logoutRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/logout", logoutCsrf, sessionA.RefreshCookiePair);
        var responses = await SendConcurrentlyAsync(refreshClient, refreshRequest, logoutClient, logoutRequest);
        using var refreshResponse = responses[0];
        using var logoutResponse = responses[1];

        Assert.Contains(refreshResponse.StatusCode, new[]
        {
            HttpStatusCode.OK,
            HttpStatusCode.Unauthorized,
            HttpStatusCode.ServiceUnavailable,
        });
        Assert.Contains(logoutResponse.StatusCode, new[]
        {
            HttpStatusCode.NoContent,
            HttpStatusCode.ServiceUnavailable,
        });
        if (logoutResponse.StatusCode == HttpStatusCode.NoContent)
            AssertRefreshCookieWasDeleted(logoutResponse);

        var snapshots = await helpers.GetRefreshTokenSnapshotsAsync(user.Id);
        var targetFamily = snapshots.Where(token => token.FamilyId == sessionA.FamilyId).ToArray();
        Assert.NotEmpty(targetFamily);
        Assert.Empty(targetFamily.Where(token => token.ConsumedAt is null && token.RevokedAt is null));
        Assert.Contains(targetFamily, token => token.RevokedAt is not null);
        Assert.Contains(snapshots, token => token.FamilyId == sessionB.FamilyId && token.RevokedAt is null);

        using var independentRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", independentCsrf, sessionB.RefreshCookiePair);
        using var independentResponse = await independentClient.SendAsync(independentRequest);
        Assert.Equal(HttpStatusCode.OK, independentResponse.StatusCode);
    }

    [Fact]
    public async Task Logout_RevokesOnlyCurrentFamilyAndRemainsIdempotentWithoutCredentials()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var clientA = helpers.CreateStatelessHttpsClient();
        using var clientB = helpers.CreateStatelessHttpsClient();
        var password = IntegrationTestHelpers.CreateValidPassword();
        var user = await helpers.CreateUserWithPasswordAsync(password, "User");
        var sessionA = await LoginForSessionAsync(helpers, clientA, user.Email!, password, user.Id);
        var sessionB = await LoginForSessionAsync(helpers, clientB, user.Email!, password, user.Id);
        var csrfA = await IntegrationTestHelpers.AcquireCsrfContextAsync(clientA);
        var csrfB = await IntegrationTestHelpers.AcquireCsrfContextAsync(clientB);

        using var logoutRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/logout", csrfA, sessionA.RefreshCookiePair);
        using var logout = await clientA.SendAsync(logoutRequest);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        AssertRefreshCookieWasDeleted(logout);

        using var revokedRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfA, sessionA.RefreshCookiePair);
        using var revoked = await clientA.SendAsync(revokedRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);

        using var otherSessionRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfB, sessionB.RefreshCookiePair);
        using var otherSession = await clientB.SendAsync(otherSessionRequest);
        Assert.Equal(HttpStatusCode.OK, otherSession.StatusCode);

        foreach (var invalidRefreshCookie in new string?[] { null, "refreshToken=invalid" })
        {
            using var idempotentRequest = IntegrationTestHelpers.CreateCookieRequest(
                HttpMethod.Post, "/api/auth/logout", csrfA, invalidRefreshCookie);
            using var idempotent = await clientA.SendAsync(idempotentRequest);
            Assert.Equal(HttpStatusCode.NoContent, idempotent.StatusCode);
        }
    }

    [Fact]
    public async Task Refresh_LockedOutOrUnconfirmedUserRevokesFamilyClearsCookieAndRejectsReplacement()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var clientA = helpers.CreateStatelessHttpsClient();
        using var clientB = helpers.CreateStatelessHttpsClient();
        var password = IntegrationTestHelpers.CreateValidPassword();

        var lockedUser = await helpers.CreateUserWithPasswordAsync(password, "User");
        var lockedSession = await LoginForSessionAsync(helpers, clientA, lockedUser.Email!, password, lockedUser.Id);
        var csrfA = await IntegrationTestHelpers.AcquireCsrfContextAsync(clientA);
        using (var scope = fixture.Factory!.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var target = await users.FindByIdAsync(lockedUser.Id) ?? throw new InvalidOperationException();
            Assert.True((await users.SetLockoutEndDateAsync(target, DateTimeOffset.UtcNow.AddMinutes(15))).Succeeded);
        }

        using var lockedRefreshRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfA, lockedSession.RefreshCookiePair);
        using var lockedRefresh = await clientA.SendAsync(lockedRefreshRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, lockedRefresh.StatusCode);
        AssertRefreshCookieWasDeleted(lockedRefresh);

        var lockedSnapshots = await helpers.GetRefreshTokenSnapshotsAsync(lockedUser.Id);
        var lockedFamily = lockedSnapshots.Where(token => token.FamilyId == lockedSession.FamilyId).ToArray();
        Assert.Equal(2, lockedFamily.Length);
        Assert.DoesNotContain(lockedFamily, token => token.ConsumedAt is null && token.RevokedAt is null);
        Assert.Contains(lockedFamily, token => token.RevocationReason == "RefreshPostRotationFailed");

        var unconfirmedUser = await helpers.CreateUserWithPasswordAsync(password, "User");
        var unconfirmedSession = await LoginForSessionAsync(helpers, clientB, unconfirmedUser.Email!, password, unconfirmedUser.Id);
        var csrfB = await IntegrationTestHelpers.AcquireCsrfContextAsync(clientB);
        using (var scope = fixture.Factory!.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var target = await users.FindByIdAsync(unconfirmedUser.Id) ?? throw new InvalidOperationException();
            target.EmailConfirmed = false;
            Assert.True((await users.UpdateAsync(target)).Succeeded);
        }

        using var unconfirmedRefreshRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfB, unconfirmedSession.RefreshCookiePair);
        using var unconfirmedRefresh = await clientB.SendAsync(unconfirmedRefreshRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, unconfirmedRefresh.StatusCode);
        AssertRefreshCookieWasDeleted(unconfirmedRefresh);

        var unconfirmedSnapshots = await helpers.GetRefreshTokenSnapshotsAsync(unconfirmedUser.Id);
        var unconfirmedFamily = unconfirmedSnapshots.Where(token => token.FamilyId == unconfirmedSession.FamilyId).ToArray();
        Assert.Equal(2, unconfirmedFamily.Length);
        Assert.DoesNotContain(unconfirmedFamily, token => token.ConsumedAt is null && token.RevokedAt is null);
        Assert.Contains(unconfirmedFamily, token => token.RevocationReason == "RefreshPostRotationFailed");
    }

    [Fact]
    public async Task RevokeAllForUser_RevokesMultipleActiveFamiliesInSqlServerWithoutAffectingOtherUsers()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var clientA1 = helpers.CreateStatelessHttpsClient();
        using var clientA2 = helpers.CreateStatelessHttpsClient();
        using var clientB = helpers.CreateStatelessHttpsClient();
        var password = IntegrationTestHelpers.CreateValidPassword();
        var targetUser = await helpers.CreateUserWithPasswordAsync(password, "User");
        var otherUser = await helpers.CreateUserWithPasswordAsync(password, "User");

        var targetSession1 = await LoginForSessionAsync(helpers, clientA1, targetUser.Email!, password, targetUser.Id);
        var targetSession2 = await LoginForSessionAsync(helpers, clientA2, targetUser.Email!, password, targetUser.Id);
        var otherSession = await LoginForSessionAsync(helpers, clientB, otherUser.Email!, password, otherUser.Id);
        var csrfA1 = await IntegrationTestHelpers.AcquireCsrfContextAsync(clientA1);
        var csrfA2 = await IntegrationTestHelpers.AcquireCsrfContextAsync(clientA2);
        var csrfB = await IntegrationTestHelpers.AcquireCsrfContextAsync(clientB);

        int revokedCount;
        using (var scope = fixture.Factory!.Services.CreateScope())
        {
            var refreshTokens = scope.ServiceProvider.GetRequiredService<IRefreshTokenService>();
            revokedCount = await refreshTokens.RevokeAllForUserAsync(targetUser.Id, "PasswordReset");
        }

        Assert.Equal(2, revokedCount);
        var targetSnapshots = await helpers.GetRefreshTokenSnapshotsAsync(targetUser.Id);
        Assert.All(targetSnapshots, token =>
        {
            Assert.NotNull(token.RevokedAt);
            Assert.Equal("PasswordReset", token.RevocationReason);
        });

        using var refresh1Request = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfA1, targetSession1.RefreshCookiePair);
        using var refresh1 = await clientA1.SendAsync(refresh1Request);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh1.StatusCode);

        using var refresh2Request = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfA2, targetSession2.RefreshCookiePair);
        using var refresh2 = await clientA2.SendAsync(refresh2Request);
        Assert.Equal(HttpStatusCode.Unauthorized, refresh2.StatusCode);

        using var otherRequest = IntegrationTestHelpers.CreateCookieRequest(
            HttpMethod.Post, "/api/auth/refresh", csrfB, otherSession.RefreshCookiePair);
        using var otherResponse = await clientB.SendAsync(otherRequest);
        Assert.Equal(HttpStatusCode.OK, otherResponse.StatusCode);
    }

    private static async Task<SessionWithFamily> LoginForSessionAsync(
        IntegrationTestHelpers helpers,
        HttpClient client,
        string email,
        string password,
        string userId)
    {
        var priorFamilies = (await helpers.GetRefreshTokenSnapshotsAsync(userId))
            .Select(token => token.FamilyId)
            .ToHashSet();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { Email = email, Password = password }),
        };
        request.Headers.Add("Origin", IntegrationTestApplicationFactory.AllowedOrigin);
        using var response = await client.SendAsync(request);
        var login = await IntegrationTestHelpers.ReadSuccessfulLoginAsync(response);
        var snapshots = await helpers.GetRefreshTokenSnapshotsAsync(userId);
        var active = Assert.Single(snapshots, token =>
            !priorFamilies.Contains(token.FamilyId) && token.RevokedAt is null && token.ConsumedAt is null);
        return new SessionWithFamily(login.AccessToken, login.RefreshCookiePair, active.FamilyId);
    }

    private static bool SameCookieValue(string leftPair, string rightPair) =>
        string.Equals(leftPair[(leftPair.IndexOf('=') + 1)..], rightPair[(rightPair.IndexOf('=') + 1)..], StringComparison.Ordinal);

    private static async Task<HttpResponseMessage[]> SendConcurrentlyAsync(
        HttpClient firstClient,
        HttpRequestMessage firstRequest,
        HttpClient secondClient,
        HttpRequestMessage secondRequest)
    {
        var startGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstReady = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondReady = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstTask = SendAtGateAsync(firstClient, firstRequest, firstReady, startGate.Task);
        var secondTask = SendAtGateAsync(secondClient, secondRequest, secondReady, startGate.Task);
        await Task.WhenAll(firstReady.Task, secondReady.Task);
        startGate.SetResult(true);
        return await Task.WhenAll(firstTask, secondTask);
    }

    private static async Task<HttpResponseMessage> SendAtGateAsync(
        HttpClient client,
        HttpRequestMessage request,
        TaskCompletionSource<bool> ready,
        Task start)
    {
        ready.SetResult(true);
        await start;
        return await client.SendAsync(request);
    }

    private static void AssertRefreshCookieWasDeleted(HttpResponseMessage response)
    {
        var header = IntegrationTestHelpers.GetSetCookieHeader(response, IntegrationTestHelpers.RefreshCookieName);
        var cookiePair = header.Split(';', 2, StringSplitOptions.TrimEntries)[0];
        Assert.Equal(IntegrationTestHelpers.RefreshCookieName + "=", cookiePair);
        var attributes = header.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(part => part.Split('=', 2, StringSplitOptions.TrimEntries))
            .ToDictionary(parts => parts[0], parts => parts.Length == 1 ? null : parts[1], StringComparer.OrdinalIgnoreCase);
        Assert.True(attributes.ContainsKey("Secure"));
        Assert.True(attributes.ContainsKey("HttpOnly"));
        Assert.Equal("/api/auth", attributes["Path"]);
        Assert.Equal("Lax", attributes["SameSite"], ignoreCase: true);
        Assert.True(attributes.TryGetValue("Expires", out var expiryText));
        Assert.True(DateTimeOffset.TryParse(expiryText, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var expiry));
        Assert.True(expiry < DateTimeOffset.UtcNow);
    }

    private sealed record SessionWithFamily(string AccessToken, string RefreshCookiePair, Guid FamilyId);
    private sealed record LoginBody(string AccessToken);
    private sealed record ProblemBody(string? Title, string? Detail);
}
