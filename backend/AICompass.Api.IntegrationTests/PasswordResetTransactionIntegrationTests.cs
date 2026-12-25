using System.Net;
using System.Net.Http.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Contracts;
using AICompass.Api.Models;
using AICompass.Api.Services;
using AICompass.Api.Services.RefreshTokens;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class PasswordResetTransactionIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task ResetPassword_WhenRevocationFails_RollsBackPasswordChange()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var oldPassword = IntegrationTestHelpers.CreateValidPassword();
        var user = await helpers.CreateUserWithPasswordAsync(oldPassword, ApplicationRoles.User);

        // Create an active refresh-token family on the shared DB.
        using (var normalClient = helpers.CreateHttpsCookieClient())
        {
            using var login = await normalClient.PostAsJsonAsync("/api/auth/login", new { Email = user.Email!, Password = oldPassword });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        string resetToken;
        await using (var scope = fixture.Factory!.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var found = await userManager.FindByIdAsync(user.Id);
            resetToken = await userManager.GeneratePasswordResetTokenAsync(found!);
        }

        var revocationSwitch = new RevocationFailureSwitch { ShouldThrow = true };
        using var failingFactory = new IntegrationTestApplicationFactory(
            fixture.Database,
            configureTestServices: services =>
            {
                services.AddSingleton(revocationSwitch);
                services.RemoveAll<IRefreshTokenService>();
                services.AddScoped<IRefreshTokenService>(provider =>
                    new FailingRevokeRefreshTokenService(
                        new RefreshTokenService(
                            provider.GetRequiredService<IRefreshTokenStore>(),
                            provider.GetRequiredService<IRefreshTokenCodec>(),
                            provider.GetRequiredService<TimeProvider>()),
                        provider.GetRequiredService<RevocationFailureSwitch>()));
            });
        failingFactory.StartHostWithIsolatedConfiguration();

        using var failingClient = new HttpClient(failingFactory.Server.CreateHandler(), disposeHandler: true)
        {
            BaseAddress = new Uri("https://localhost"),
        };

        var newPassword = IntegrationTestHelpers.CreateValidPassword() + "!7Q";
        using var resetResp = await failingClient.PostAsJsonAsync("/api/auth/reset-password", new
        {
            UserId = user.Id,
            Token = resetToken,
            NewPassword = newPassword,
        });
        Assert.Equal(HttpStatusCode.InternalServerError, resetResp.StatusCode);

        // Password change must have been rolled back: old password still logs in, new password does not.
        using var verifyClient = helpers.CreateHttpsCookieClient();
        using var oldLogin = await verifyClient.PostAsJsonAsync("/api/auth/login", new { Email = user.Email!, Password = oldPassword });
        Assert.Equal(HttpStatusCode.OK, oldLogin.StatusCode);

        using var newLogin = await verifyClient.PostAsJsonAsync("/api/auth/login", new { Email = user.Email!, Password = newPassword });
        Assert.Equal(HttpStatusCode.Unauthorized, newLogin.StatusCode);

        // Active refresh tokens remain unrevoked (outside the rolled-back reset).
        var tokens = await helpers.GetRefreshTokenSnapshotsAsync(user.Id);
        Assert.Contains(tokens, t => t.RevokedAt is null);
    }

    [Fact]
    public async Task ResetPassword_WhenTokenOrPolicyFails_DoesNotRevokeActiveSessions()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var password = IntegrationTestHelpers.CreateValidPassword();
        var user = await helpers.CreateUserWithPasswordAsync(password, ApplicationRoles.User);

        using var client = helpers.CreateHttpsCookieClient();
        using var login = await client.PostAsJsonAsync("/api/auth/login", new { Email = user.Email!, Password = password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);

        using var badTokenResp = await client.PostAsJsonAsync("/api/auth/reset-password", new
        {
            UserId = user.Id,
            Token = "invalid-token",
            NewPassword = IntegrationTestHelpers.CreateValidPassword() + "!8W",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badTokenResp.StatusCode);

        var tokens = await helpers.GetRefreshTokenSnapshotsAsync(user.Id);
        Assert.NotEmpty(tokens);
        Assert.All(tokens, t => Assert.Null(t.RevokedAt));
    }

    [Fact]
    public async Task ResetPassword_WhenCancelledDuringRevocation_RollsBackPasswordChange()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var oldPassword = IntegrationTestHelpers.CreateValidPassword();
        var user = await helpers.CreateUserWithPasswordAsync(oldPassword, ApplicationRoles.User);

        using (var client = helpers.CreateHttpsCookieClient())
        {
            using var login = await client.PostAsJsonAsync("/api/auth/login", new { Email = user.Email!, Password = oldPassword });
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }

        string resetToken;
        await using (var scope = fixture.Factory!.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            resetToken = await userManager.GeneratePasswordResetTokenAsync((await userManager.FindByIdAsync(user.Id))!);
        }

        using var cts = new CancellationTokenSource();
        var revocationSwitch = new RevocationFailureSwitch { CancelSource = cts };
        using var cancelFactory = new IntegrationTestApplicationFactory(
            fixture.Database,
            configureTestServices: services =>
            {
                services.AddSingleton(revocationSwitch);
                services.RemoveAll<IRefreshTokenService>();
                services.AddScoped<IRefreshTokenService>(provider =>
                    new FailingRevokeRefreshTokenService(
                        new RefreshTokenService(
                            provider.GetRequiredService<IRefreshTokenStore>(),
                            provider.GetRequiredService<IRefreshTokenCodec>(),
                            provider.GetRequiredService<TimeProvider>()),
                        provider.GetRequiredService<RevocationFailureSwitch>()));
            });
        cancelFactory.StartHostWithIsolatedConfiguration();

        var newPassword = IntegrationTestHelpers.CreateValidPassword() + "!6M";
        await using (var scope = cancelFactory.Services.CreateAsyncScope())
        {
            var resetService = scope.ServiceProvider.GetRequiredService<IPasswordResetService>();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                resetService.ResetPasswordAsync(
                    new ResetPasswordRequest(user.Id, resetToken, newPassword),
                    cts.Token));
        }

        using var verifyClient = helpers.CreateHttpsCookieClient();
        using var oldLogin = await verifyClient.PostAsJsonAsync("/api/auth/login", new { Email = user.Email!, Password = oldPassword });
        Assert.Equal(HttpStatusCode.OK, oldLogin.StatusCode);

        using var newLogin = await verifyClient.PostAsJsonAsync("/api/auth/login", new { Email = user.Email!, Password = newPassword });
        Assert.Equal(HttpStatusCode.Unauthorized, newLogin.StatusCode);

        var tokens = await helpers.GetRefreshTokenSnapshotsAsync(user.Id);
        Assert.Contains(tokens, t => t.RevokedAt is null);
    }

    private sealed class RevocationFailureSwitch
    {
        public bool ShouldThrow { get; set; }
        public CancellationTokenSource? CancelSource { get; set; }
    }

    private sealed class FailingRevokeRefreshTokenService(
        IRefreshTokenService inner,
        RevocationFailureSwitch failureSwitch) : IRefreshTokenService
    {
        public Task<RefreshTokenOperationResult> CreateFamilyAsync(string userId, CancellationToken cancellationToken = default) =>
            inner.CreateFamilyAsync(userId, cancellationToken);

        public Task<RefreshTokenOperationResult> RotateAsync(string? presentedToken, CancellationToken cancellationToken = default) =>
            inner.RotateAsync(presentedToken, cancellationToken);

        public Task<bool> RevokeFamilyAsync(string userId, Guid familyId, string reason, CancellationToken cancellationToken = default) =>
            inner.RevokeFamilyAsync(userId, familyId, reason, cancellationToken);

        public Task<int> RevokeAllForUserAsync(string userId, string reason, CancellationToken cancellationToken = default)
        {
            if (failureSwitch.CancelSource is { } cts)
            {
                cts.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (failureSwitch.ShouldThrow)
            {
                throw new InvalidOperationException("Simulated revocation failure.");
            }

            return inner.RevokeAllForUserAsync(userId, reason, cancellationToken);
        }

        public Task LogoutAsync(string? presentedToken, CancellationToken cancellationToken = default) =>
            inner.LogoutAsync(presentedToken, cancellationToken);
    }
}
