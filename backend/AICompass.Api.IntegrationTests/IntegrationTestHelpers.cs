using System.Net.Http.Json;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Services.RefreshTokens;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Sdk;

namespace AICompass.Api.IntegrationTests;

public sealed class IntegrationTestHelpers(IntegrationTestCollectionFixture fixture)
{
    public const string RefreshCookieName = "refreshToken";
    public const string AntiforgeryCookieName = "AICompass.Antiforgery";

    public HttpClient CreateHttpsCookieClient()
    {
        EnsureReady();
        return fixture.Factory!.CreatePersistentCookieClient();
    }

    public void SkipIfDatabaseFixtureDisabled()
    {
        if (!fixture.Database.IsEnabled)
            throw SkipException.ForSkip(
                $"Set {SqlServerIntegrationFixture.ContainerOptInVariable}=1 and {SqlServerIntegrationFixture.MigrationOptInVariable}=1 to run these SQL Server integration tests.");

        if (fixture.Factory is null)
            throw new InvalidOperationException("The opted-in integration-test host was not initialized.");
    }

    public HttpClient CreateStatelessHttpsClient()
    {
        EnsureReady();
        return new HttpClient(fixture.Factory!.Server.CreateHandler(), disposeHandler: true)
        {
            BaseAddress = new Uri("https://localhost"),
        };
    }

    public Task<ApplicationUser> CreateUserAsync(params string[] roles) => CreateUserWithPasswordAsync(CreateValidPassword(), roles);

    public async Task<ApplicationUser> CreateUserWithPasswordAsync(string password, params string[] roles)
    {
        EnsureReady();
        using var scope = fixture.Factory!.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"it-{Guid.NewGuid():N}@integration.test";
        var user = new ApplicationUser
        {
            UserName = email,
            Email = email,
            FullName = "Integration Test User",
            EmailConfirmed = true,
        };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded) throw new InvalidOperationException("Could not create an isolated integration test user.");
        if (roles.Length != 0)
        {
            var roleResult = await users.AddToRolesAsync(user, roles);
            if (!roleResult.Succeeded) throw new InvalidOperationException("Could not assign integration test roles.");
        }
        return user;
    }

    public async Task<ApplicationUser?> FindUserByEmailAsync(string email)
    {
        EnsureReady();
        using var scope = fixture.Factory!.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        return await users.FindByEmailAsync(email);
    }

    public async Task<bool> GetEmailConfirmedAsync(string userId)
    {
        EnsureReady();
        using var scope = fixture.Factory!.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(userId)
                   ?? throw new InvalidOperationException("The integration test user was not found.");
        return await users.IsEmailConfirmedAsync(user);
    }

    public static void AddOriginAndCsrf(HttpRequestMessage request, string requestToken)
    {
        request.Headers.Add("Origin", IntegrationTestApplicationFactory.AllowedOrigin);
        request.Headers.Add("X-CSRF-TOKEN", requestToken);
    }

    public static async Task<string> AcquireCsrfTokenAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/api/auth/csrf");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<CsrfTokenBody>()
                   ?? throw new InvalidOperationException("The CSRF endpoint returned no token response.");
        return body.RequestToken;
    }

    public static async Task<CsrfTestContext> AcquireCsrfContextAsync(HttpClient client)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/csrf");
        request.Headers.Add("Origin", IntegrationTestApplicationFactory.AllowedOrigin);
        using var response = await client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<CsrfTokenBody>()
                   ?? throw new InvalidOperationException("The CSRF endpoint returned no token response.");
        return new CsrfTestContext(body.RequestToken, GetCookiePair(response, AntiforgeryCookieName));
    }

    public static async Task<LoginTestSession> ReadSuccessfulLoginAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        var payload = await response.Content.ReadFromJsonAsync<LoginBody>()
                      ?? throw new InvalidOperationException("The login endpoint returned no response body.");
        return new LoginTestSession(payload.AccessToken, GetCookiePair(response, RefreshCookieName));
    }

    public static string GetCookiePair(HttpResponseMessage response, string cookieName)
    {
        var header = GetSetCookieHeader(response, cookieName);
        return header.Split(';', 2, StringSplitOptions.TrimEntries)[0];
    }

    public static string GetSetCookieHeader(HttpResponseMessage response, string cookieName)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
            throw new InvalidOperationException("The response did not include the expected cookie.");

        foreach (var value in values)
        {
            var pair = value.Split(';', 2, StringSplitOptions.TrimEntries)[0];
            if (pair.StartsWith(cookieName + "=", StringComparison.Ordinal)) return value;
        }
        throw new InvalidOperationException("The response did not include the expected cookie.");
    }

    public static HttpRequestMessage CreateCookieRequest(
        HttpMethod method,
        string path,
        CsrfTestContext csrf,
        string? refreshCookiePair = null,
        string? csrfToken = null,
        string? origin = null)
    {
        var request = new HttpRequestMessage(method, path);
        AddOriginAndCsrf(request, csrfToken ?? csrf.RequestToken);
        if (origin is not null)
        {
            request.Headers.Remove("Origin");
            if (origin.Length > 0) request.Headers.Add("Origin", origin);
        }
        var cookies = refreshCookiePair is null
            ? csrf.AntiforgeryCookiePair
            : csrf.AntiforgeryCookiePair + "; " + refreshCookiePair;
        request.Headers.Add("Cookie", cookies);
        return request;
    }

    public async Task<IReadOnlyList<RefreshTokenSnapshot>> GetRefreshTokenSnapshotsAsync(string userId)
    {
        EnsureReady();
        using var scope = fixture.Factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
        return await db.RefreshTokens.AsNoTracking()
            .Where(token => token.UserId == userId)
            .Select(token => new RefreshTokenSnapshot(
                token.Id,
                token.FamilyId,
                token.ReplacedByTokenId,
                token.ConsumedAt,
                token.RevokedAt,
                token.RevocationReason,
                token.ExpiresAt))
            .ToListAsync();
    }

    public async Task<IReadOnlyList<EmailOutboxSnapshot>> GetEmailOutboxSnapshotsAsync(string recipient)
    {
        EnsureReady();
        using var scope = fixture.Factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
        return await db.EmailOutboxMessages.AsNoTracking()
            .Where(message => message.Recipient == recipient)
            .Select(message => new EmailOutboxSnapshot(message.Id, message.Status, message.AttemptCount,
                message.CreatedAt, message.NextAttemptAt, message.SentAt, message.CompletedAt, message.ProcessingStartedAt))
            .ToListAsync();
    }

    public async Task<IReadOnlyList<string>> GetUserRolesAsync(string userId)
    {
        EnsureReady();
        using var scope = fixture.Factory!.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(userId)
                   ?? throw new InvalidOperationException("The integration test user was not found.");
        return (await users.GetRolesAsync(user)).ToArray();
    }

    public async Task<DateTimeOffset?> GetUserLockoutEndAsync(string userId)
    {
        EnsureReady();
        using var scope = fixture.Factory!.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByIdAsync(userId)
                   ?? throw new InvalidOperationException("The integration test user was not found.");
        return await users.GetLockoutEndDateAsync(user);
    }

    public async Task<string> SeedExpiredRefreshTokenAsync(ApplicationUser user)
    {
        EnsureReady();
        using var scope = fixture.Factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
        var generated = new RefreshTokenCodec().Generate();
        var now = DateTimeOffset.UtcNow;
        db.RefreshTokens.Add(new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            TokenHash = generated.TokenHash,
            FamilyId = Guid.NewGuid(),
            CreatedAt = now.AddDays(-40),
            ExpiresAt = now.AddDays(-10),
            FamilyExpiresAt = now.AddDays(-1),
        });
        await db.SaveChangesAsync();
        return generated.RawToken;
    }

    public static string CreateValidPassword() => $"Aa1!{Guid.NewGuid():N}x";

    private void EnsureReady()
    {
        SkipIfDatabaseFixtureDisabled();
    }

    private sealed record CsrfTokenBody(string RequestToken);
    private sealed record LoginBody(string AccessToken);
}

public sealed record CsrfTestContext(string RequestToken, string AntiforgeryCookiePair);
public sealed record LoginTestSession(string AccessToken, string RefreshCookiePair);
public sealed record RefreshTokenSnapshot(
    Guid Id,
    Guid FamilyId,
    Guid? ReplacedByTokenId,
    DateTimeOffset? ConsumedAt,
    DateTimeOffset? RevokedAt,
    string? RevocationReason,
    DateTimeOffset ExpiresAt);
public sealed record EmailOutboxSnapshot(
    Guid Id,
    EmailOutboxStatus Status,
    int AttemptCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset NextAttemptAt,
    DateTimeOffset? SentAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? ProcessingStartedAt);
