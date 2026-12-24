using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AICompass.Api.Email;
using AICompass.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class EmailVerificationIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task Registration_EnqueuesProtectedConfirmationAndCommitsUserRoleAtomically()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var email = NewEmail();

        using var response = await RegisterAsync(client, email);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        var body = await response.Content.ReadFromJsonAsync<RegistrationBody>();
        Assert.Equal(GenericRegistrationMessage, body?.Message);
        using (var responseJson = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            var propertyNames = responseJson.RootElement.EnumerateObject().Select(property => property.Name).ToArray();
            Assert.DoesNotContain(propertyNames, name => name.Contains("token", StringComparison.OrdinalIgnoreCase));
        }
        var user = await helpers.FindUserByEmailAsync(email);
        Assert.NotNull(user);
        Assert.False(await helpers.GetEmailConfirmedAsync(user.Id));
        Assert.Equal(["User"], await helpers.GetUserRolesAsync(user.Id));
        Assert.Empty(await helpers.GetRefreshTokenSnapshotsAsync(user.Id));

        var message = await fixture.Factory!.EmailSender.WaitForMessageAsync(email, TimeSpan.FromSeconds(10));
        Assert.Equal(email, message.To);
        var uri = ExtractConfirmationUri(message);
        Assert.Equal(IntegrationTestApplicationFactory.AllowedOrigin, uri.GetLeftPart(UriPartial.Authority));
        Assert.Equal("/confirm-email", uri.AbsolutePath);
        Assert.Contains("token=", uri.Fragment, StringComparison.Ordinal);
        var confirmationRequest = ReadConfirmationRequest(message);

        var row = await WaitForOutboxAsync(helpers, email, item => item.Status == EmailOutboxStatus.Sent);
        Assert.Equal(EmailOutboxStatus.Sent, row.Status);
        Assert.NotNull(row.SentAt);
        using var scope = fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AICompass.Api.Data.AICompassDbContext>();
        var persisted = await db.EmailOutboxMessages.AsNoTracking().SingleAsync(item => item.Id == row.Id);
        Assert.False(persisted.ProtectedPayload.Contains("token=", StringComparison.OrdinalIgnoreCase));
        Assert.False(persisted.ProtectedPayload.Contains(confirmationRequest.Token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Registration_DuplicateAndConcurrentDuplicateReturnIdenticalGenericResponseWithoutChangingAccount()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var originalUser = await helpers.CreateUserAsync("User", "Admin");
        var email = originalUser.Email!;
        var originalName = originalUser.FullName;
        var originalRoles = await helpers.GetUserRolesAsync(originalUser.Id);
        var messageCount = fixture.Factory!.EmailSender.GetSentCount(email);
        var first = RegisterAsync(client, email, "Attempted Name Change");
        var second = RegisterAsync(client, email, "Another Name Change");
        using var responseOne = await first;
        using var responseTwo = await second;

        Assert.Equal(HttpStatusCode.Accepted, responseOne.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, responseTwo.StatusCode);
        var genericOne = await responseOne.Content.ReadAsStringAsync();
        var genericTwo = await responseTwo.Content.ReadAsStringAsync();
        Assert.Equal(genericOne, genericTwo);
        Assert.Equal(GenericRegistrationJson, genericOne);
        Assert.False(responseOne.Headers.Contains("Set-Cookie"));
        Assert.False(responseTwo.Headers.Contains("Set-Cookie"));
        var unchanged = await helpers.FindUserByEmailAsync(email);
        Assert.NotNull(unchanged);
        Assert.Equal(originalName, unchanged.FullName);
        Assert.Equal(originalRoles, await helpers.GetUserRolesAsync(originalUser.Id));
        Assert.Equal(messageCount, fixture.Factory.EmailSender.GetSentCount(email));
        Assert.Empty(await helpers.GetEmailOutboxSnapshotsAsync(email));
    }

    [Fact]
    public async Task Registration_ConcurrentFirstRequestsCreateOneUnverifiedAccountAndOneOutboxMessage()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var email = NewEmail();
        var responses = await Task.WhenAll(
            RegisterAsync(client, email, "Concurrent User A"),
            RegisterAsync(client, email, "Concurrent User B"));
        try
        {
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.Accepted, response.StatusCode));
            var bodies = await Task.WhenAll(responses.Select(response => response.Content.ReadAsStringAsync()));
            Assert.All(bodies, body => Assert.Equal(GenericRegistrationJson, body));
            Assert.All(responses, response => Assert.False(response.Headers.Contains("Set-Cookie")));
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }

        var user = await helpers.FindUserByEmailAsync(email);
        Assert.NotNull(user);
        Assert.False(await helpers.GetEmailConfirmedAsync(user.Id));
        Assert.Equal(["User"], await helpers.GetUserRolesAsync(user.Id));
        Assert.Single(await helpers.GetEmailOutboxSnapshotsAsync(email));
        Assert.Empty(await helpers.GetRefreshTokenSnapshotsAsync(user.Id));
        await fixture.Factory!.EmailSender.WaitForMessageAsync(email, TimeSpan.FromSeconds(10));
        Assert.Equal(1, fixture.Factory.EmailSender.GetSentCount(email));
    }

    [Fact]
    public async Task Registration_RollsBackAccountAndRoleWhenConfirmationPreparationFails()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var email = NewEmail();
        fixture.Factory!.Services.GetRequiredService<RegistrationMessageFactoryFailureSwitch>()
            .FailNextMessagePreparation();

        using var response = await RegisterAsync(client, email);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(GenericRegistrationMessage,
            (await response.Content.ReadFromJsonAsync<RegistrationBody>())?.Message);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Null(await helpers.FindUserByEmailAsync(email));
        Assert.Empty(await helpers.GetEmailOutboxSnapshotsAsync(email));
        Assert.Equal(0, fixture.Factory.EmailSender.GetSentCount(email));
    }

    [Fact]
    public async Task Registration_RollsBackPersistedUserRoleAndOutboxWhenPostEnqueueFailureOccurs()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var email = NewEmail();
        fixture.Factory!.Services.GetRequiredService<OutboxPersistenceFailureSwitch>()
            .FailNextAfterPersistence();

        using var response = await RegisterAsync(client, email);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(GenericRegistrationMessage,
            (await response.Content.ReadFromJsonAsync<RegistrationBody>())?.Message);
        Assert.Null(await helpers.FindUserByEmailAsync(email));
        Assert.Empty(await helpers.GetEmailOutboxSnapshotsAsync(email));
        Assert.Equal(0, fixture.Factory.EmailSender.GetSentCount(email));
    }

    [Fact]
    public async Task Confirmation_RejectsInvalidExpiredAndReusedTokensAndUnverifiedLogin()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();

        var invalidEmail = NewEmail();
        using var invalidRegistration = await RegisterAsync(client, invalidEmail);
        var invalidMessage = await fixture.Factory!.EmailSender.WaitForMessageAsync(invalidEmail, TimeSpan.FromSeconds(10));
        var invalidRequest = ReadConfirmationRequest(invalidMessage);
        using var invalidResponse = await ConfirmAsync(client, invalidRequest with { Token = "invalid-confirmation-token" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);
        var invalidUser = await helpers.FindUserByEmailAsync(invalidEmail);
        Assert.NotNull(invalidUser);
        Assert.False(await helpers.GetEmailConfirmedAsync(invalidUser.Id));
        using var unverifiedLogin = await LoginAsync(client, invalidEmail, RegistrationPassword);
        Assert.Equal(HttpStatusCode.Unauthorized, unverifiedLogin.StatusCode);
        Assert.Empty(await helpers.GetRefreshTokenSnapshotsAsync(invalidUser.Id));

        var expiredEmail = NewEmail();
        using var expiredRegistration = await RegisterAsync(client, expiredEmail);
        var expiredMessage = await fixture.Factory.EmailSender.WaitForMessageAsync(expiredEmail, TimeSpan.FromSeconds(10));
        var expiredRequest = ReadConfirmationRequest(expiredMessage);
        await Task.Delay(TimeSpan.FromSeconds(16));
        using var expiredResponse = await ConfirmAsync(client, expiredRequest);
        Assert.Equal(HttpStatusCode.BadRequest, expiredResponse.StatusCode);
        var expiredUser = await helpers.FindUserByEmailAsync(expiredEmail);
        Assert.NotNull(expiredUser);
        Assert.False(await helpers.GetEmailConfirmedAsync(expiredUser.Id));

        var validEmail = NewEmail();
        using var validRegistration = await RegisterAsync(client, validEmail);
        var validMessage = await fixture.Factory.EmailSender.WaitForMessageAsync(validEmail, TimeSpan.FromSeconds(10));
        var validRequest = ReadConfirmationRequest(validMessage);
        using var confirmed = await ConfirmAsync(client, validRequest);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.DoesNotContain("token", await confirmed.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        using var reused = await ConfirmAsync(client, validRequest);
        Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);
        var verifiedUser = await helpers.FindUserByEmailAsync(validEmail);
        Assert.NotNull(verifiedUser);
        Assert.True(await helpers.GetEmailConfirmedAsync(verifiedUser.Id));

        using var verifiedLogin = await LoginAsync(client, validEmail, RegistrationPassword);
        Assert.Equal(HttpStatusCode.OK, verifiedLogin.StatusCode);
    }

    [Fact]
    public async Task Confirmation_ConcurrentSubmissionOfOneTokenConfirmsOnlyOnce()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var email = NewEmail();
        using var registration = await RegisterAsync(client, email);
        Assert.Equal(HttpStatusCode.Accepted, registration.StatusCode);
        var message = await fixture.Factory!.EmailSender.WaitForMessageAsync(email, TimeSpan.FromSeconds(10));
        var confirmation = ReadConfirmationRequest(message);

        var responses = await Task.WhenAll(ConfirmAsync(client, confirmation), ConfirmAsync(client, confirmation));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
            Assert.All(responses, response => Assert.NotEqual(HttpStatusCode.InternalServerError, response.StatusCode));
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }

        var user = await helpers.FindUserByEmailAsync(email);
        Assert.NotNull(user);
        Assert.True(await helpers.GetEmailConfirmedAsync(user.Id));
    }

    [Fact]
    public async Task RegistrationAndMe_ApplyTrustedFrontendCorsPolicy()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        using var allowedRegistrationPreflight = await SendPreflightAsync(client, "/api/auth/register", "POST", "content-type");
        Assert.Equal(HttpStatusCode.NoContent, allowedRegistrationPreflight.StatusCode);
        Assert.Equal(IntegrationTestApplicationFactory.AllowedOrigin,
            allowedRegistrationPreflight.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("true", allowedRegistrationPreflight.Headers.GetValues("Access-Control-Allow-Credentials"));

        using var disallowedRegistrationPreflight = await SendPreflightAsync(client, "/api/auth/register", "POST", "content-type",
            "https://untrusted.integration.test");
        Assert.False(disallowedRegistrationPreflight.Headers.Contains("Access-Control-Allow-Origin"));

        var user = await helpers.CreateUserWithPasswordAsync(RegistrationPassword, "User");
        using var login = await LoginAsync(client, user.Email!, RegistrationPassword);
        var loginBody = await login.Content.ReadFromJsonAsync<LoginBody>();
        Assert.NotNull(loginBody);

        using var allowedMePreflight = await SendPreflightAsync(client, "/api/auth/me", "GET", "authorization");
        Assert.Equal(IntegrationTestApplicationFactory.AllowedOrigin,
            allowedMePreflight.Headers.GetValues("Access-Control-Allow-Origin").Single());
        using var disallowedMePreflight = await SendPreflightAsync(client, "/api/auth/me", "GET", "authorization",
            "https://untrusted.integration.test");
        Assert.False(disallowedMePreflight.Headers.Contains("Access-Control-Allow-Origin"));
        using var meRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        meRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", loginBody.AccessToken);
        meRequest.Headers.Add("Origin", IntegrationTestApplicationFactory.AllowedOrigin);
        using var me = await client.SendAsync(meRequest);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        Assert.Equal(IntegrationTestApplicationFactory.AllowedOrigin, me.Headers.GetValues("Access-Control-Allow-Origin").Single());
        using var disallowedMeRequest = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        disallowedMeRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", loginBody.AccessToken);
        disallowedMeRequest.Headers.Add("Origin", "https://untrusted.integration.test");
        using var disallowedMe = await client.SendAsync(disallowedMeRequest);
        Assert.Equal(HttpStatusCode.OK, disallowedMe.StatusCode);
        Assert.False(disallowedMe.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Outbox_RetriesFailuresAndStopsAtMaximumAttempts()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var email = NewEmail();
        fixture.Factory!.EmailSender.FailNextSends(3);

        using var response = await RegisterAsync(client, email);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var snapshot = await WaitForOutboxAsync(helpers, email, row => row.Status == EmailOutboxStatus.Failed);
        Assert.Equal(3, snapshot.AttemptCount);
        Assert.Null(snapshot.SentAt);
        Assert.Equal(0, fixture.Factory.EmailSender.GetSentCount(email));
    }

    [Fact]
    public async Task Outbox_RecoversAnAbandonedProcessingMessage()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var email = NewEmail();
        using var response = await RegisterAsync(client, email);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var delivered = await fixture.Factory!.EmailSender.WaitForMessageAsync(email, TimeSpan.FromSeconds(10));
        Assert.NotNull(delivered);
        var row = Assert.Single(await helpers.GetEmailOutboxSnapshotsAsync(email));
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompass.Api.Data.AICompassDbContext>();
            await db.EmailOutboxMessages.Where(item => item.Id == row.Id).ExecuteUpdateAsync(setters => setters
                .SetProperty(item => item.Status, EmailOutboxStatus.Processing)
                .SetProperty(item => item.ProcessingStartedAt, DateTimeOffset.UtcNow.AddMinutes(-10))
                .SetProperty(item => item.ClaimId, Guid.NewGuid())
                .SetProperty(item => item.SentAt, (DateTimeOffset?)null)
                .SetProperty(item => item.CompletedAt, (DateTimeOffset?)null));
        }

        var recovered = await WaitForOutboxAsync(helpers, email,
            item => item.Status == EmailOutboxStatus.Sent && item.AttemptCount >= 2);
        Assert.NotNull(recovered.SentAt);
        Assert.Equal(2, fixture.Factory.EmailSender.GetSentCount(email));
    }

    [Fact]
    public async Task Outbox_ConcurrentProcessorsDoNotClaimAnActivelyProcessedMessageTwice()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var email = NewEmail();
        fixture.Factory!.EmailSender.DeliveryDelay = TimeSpan.FromMilliseconds(500);
        try
        {
            using var response = await RegisterAsync(client, email);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            await fixture.Factory.EmailSender.WaitForInFlightAsync(email, TimeSpan.FromSeconds(10));

            async Task ProcessOneBatchAsync()
            {
                using var scope = fixture.Factory.Services.CreateScope();
                await scope.ServiceProvider.GetRequiredService<EmailOutboxProcessor>()
                    .ProcessBatchAsync(CancellationToken.None);
            }

            await Task.WhenAll(ProcessOneBatchAsync(), ProcessOneBatchAsync());
            await fixture.Factory.EmailSender.WaitForMessageAsync(email, TimeSpan.FromSeconds(10));
            Assert.Equal(1, fixture.Factory.EmailSender.GetSentCount(email));
            Assert.Equal(1, fixture.Factory.EmailSender.GetMaximumConcurrentSends(email));
        }
        finally
        {
            fixture.Factory.EmailSender.DeliveryDelay = TimeSpan.Zero;
        }
    }

    [Fact]
    public async Task Outbox_RetentionPurgesOnlyCompletedRowsOlderThanThirtyDays()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        var recipient = NewEmail();
        var now = DateTimeOffset.UtcNow;
        var old = now.AddDays(-31);
        using (var scope = fixture.Factory!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompass.Api.Data.AICompassDbContext>();
            db.EmailOutboxMessages.AddRange(
                new EmailOutboxMessage
                {
                    Id = Guid.NewGuid(), Recipient = recipient, MessageType = "ExpiredSent",
                    ProtectedPayload = "protected-test-payload", Status = EmailOutboxStatus.Sent,
                    AttemptCount = 1, CreatedAt = old, NextAttemptAt = old, SentAt = old, CompletedAt = old,
                },
                new EmailOutboxMessage
                {
                    Id = Guid.NewGuid(), Recipient = recipient, MessageType = "ExpiredFailed",
                    ProtectedPayload = "protected-test-payload", Status = EmailOutboxStatus.Failed,
                    AttemptCount = 3, CreatedAt = old, NextAttemptAt = old, CompletedAt = old,
                    LastErrorSummary = "Delivery failed (test).",
                },
                new EmailOutboxMessage
                {
                    Id = Guid.NewGuid(), Recipient = recipient, MessageType = "Pending",
                    ProtectedPayload = "protected-test-payload", Status = EmailOutboxStatus.Pending,
                    AttemptCount = 0, CreatedAt = old, NextAttemptAt = now.AddDays(1),
                },
                new EmailOutboxMessage
                {
                    Id = Guid.NewGuid(), Recipient = recipient, MessageType = "Processing",
                    ProtectedPayload = "protected-test-payload", Status = EmailOutboxStatus.Processing,
                    AttemptCount = 1, CreatedAt = old, NextAttemptAt = old,
                    ProcessingStartedAt = now.AddMinutes(1), ClaimId = Guid.NewGuid(),
                });
            await db.SaveChangesAsync();
        }

        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        IReadOnlyList<EmailOutboxSnapshot> rows;
        do
        {
            rows = await helpers.GetEmailOutboxSnapshotsAsync(recipient);
            if (rows.Count == 2) break;
            await Task.Delay(50);
        } while (DateTimeOffset.UtcNow < deadline);

        Assert.Equal(2, rows.Count);
        Assert.Contains(rows, row => row.Status == EmailOutboxStatus.Pending && row.CompletedAt is null);
        Assert.Contains(rows, row => row.Status == EmailOutboxStatus.Processing && row.CompletedAt is null);
    }

    [Fact]
    public async Task ResendConfirmation_UnconfirmedAccountQueuesFreshOutboxAndUnknownOrConfirmedAccountsAreNoOps()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();

        // 1. Register unconfirmed user and wait for initial delivery
        var email = NewEmail();
        using var regResponse = await RegisterAsync(client, email);
        Assert.Equal(HttpStatusCode.Accepted, regResponse.StatusCode);
        var firstMessage = await fixture.Factory!.EmailSender.WaitForMessageAsync(email, TimeSpan.FromSeconds(10));
        await WaitForOutboxAsync(helpers, email, item => item.Status == EmailOutboxStatus.Sent);

        // 2. Resend confirmation -> generic 202, queues a 2nd outbox message and delivers a fresh token
        using var resendResponse = await client.PostAsJsonAsync("/api/auth/resend-confirmation", new { Email = email });
        Assert.Equal(HttpStatusCode.Accepted, resendResponse.StatusCode);
        var resendBody = await resendResponse.Content.ReadFromJsonAsync<RegistrationBody>();
        Assert.Equal(GenericRegistrationMessage, resendBody?.Message);

        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (DateTimeOffset.UtcNow < deadline && fixture.Factory.EmailSender.GetSentCount(email) < 2)
        {
            await Task.Delay(25);
        }
        Assert.Equal(2, fixture.Factory.EmailSender.GetSentCount(email));

        var latestMessage = fixture.Factory.EmailSender.SentMessages
            .Last(m => string.Equals(m.To, email, StringComparison.OrdinalIgnoreCase));
        var confirmation = ReadConfirmationRequest(latestMessage);
        using var confirmResponse = await ConfirmAsync(client, confirmation);
        Assert.Equal(HttpStatusCode.OK, confirmResponse.StatusCode);

        // 3. Resend for already-confirmed account -> generic 202, no new outbox message
        using var confirmedResend = await client.PostAsJsonAsync("/api/auth/resend-confirmation", new { Email = email });
        Assert.Equal(HttpStatusCode.Accepted, confirmedResend.StatusCode);
        Assert.Equal(GenericRegistrationMessage, (await confirmedResend.Content.ReadFromJsonAsync<RegistrationBody>())?.Message);
        Assert.Equal(2, (await helpers.GetEmailOutboxSnapshotsAsync(email)).Count);

        // 4. Resend for unknown email -> identical generic 202, no outbox message
        var unknownEmail = NewEmail();
        using var unknownResend = await client.PostAsJsonAsync("/api/auth/resend-confirmation", new { Email = unknownEmail });
        Assert.Equal(HttpStatusCode.Accepted, unknownResend.StatusCode);
        Assert.Equal(GenericRegistrationMessage, (await unknownResend.Content.ReadFromJsonAsync<RegistrationBody>())?.Message);
        Assert.Empty(await helpers.GetEmailOutboxSnapshotsAsync(unknownEmail));
    }

    [Fact]
    public async Task ResendConfirmation_SkipsDuplicateWhenPendingOutboxExists()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var confirmedUser = await helpers.CreateUserAsync("User");
        var email = NewEmail();

        // Create unconfirmed user via registration, then insert a future-scheduled Pending outbox row
        using var regResponse = await RegisterAsync(client, email);
        Assert.Equal(HttpStatusCode.Accepted, regResponse.StatusCode);
        await WaitForOutboxAsync(helpers, email, item => item.Status == EmailOutboxStatus.Sent);

        using (var scope = fixture.Factory!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompass.Api.Data.AICompassDbContext>();
            db.EmailOutboxMessages.Add(new EmailOutboxMessage
            {
                Id = Guid.NewGuid(),
                Recipient = email,
                MessageType = "EmailConfirmation",
                ProtectedPayload = "pending-placeholder",
                Status = EmailOutboxStatus.Pending,
                AttemptCount = 0,
                CreatedAt = DateTimeOffset.UtcNow,
                NextAttemptAt = DateTimeOffset.UtcNow.AddMinutes(5),
            });
            await db.SaveChangesAsync();
        }

        using var resendResponse = await client.PostAsJsonAsync("/api/auth/resend-confirmation", new { Email = email });
        Assert.Equal(HttpStatusCode.Accepted, resendResponse.StatusCode);
        Assert.Equal(2, (await helpers.GetEmailOutboxSnapshotsAsync(email)).Count);
        _ = confirmedUser;
    }

    [Fact]
    public async Task Outbox_ProcessesMultipleMessagesConcurrentlyWithoutDbContextConflicts()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        var recipients = Enumerable.Range(0, 5).Select(_ => NewEmail()).ToArray();
        var futureAt = DateTimeOffset.UtcNow.AddMinutes(5);

        using (var scope = fixture.Factory!.Services.CreateScope())
        {
            var queue = scope.ServiceProvider.GetRequiredService<EmailOutboxQueue>();
            foreach (var recipient in recipients)
            {
                await queue.EnqueueAsync(
                    new EmailMessage(recipient, "Batch Test", "Plain text", "<p>Html</p>"),
                    "BatchConcurrencyTest",
                    futureAt,
                    CancellationToken.None);
            }
        }

        fixture.Factory.EmailSender.DeliveryDelay = TimeSpan.FromMilliseconds(50);
        try
        {
            using var scope = fixture.Factory.Services.CreateScope();
            var sp = scope.ServiceProvider;
            var processor = new EmailOutboxProcessor(
                sp.GetRequiredService<EmailOutboxStore>(),
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<EmailOutboxQueue>(),
                sp.GetRequiredService<IEmailSender>(),
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<EmailOutboxOptions>>(),
                new FixedTimeProvider(futureAt.AddMinutes(1)),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<EmailOutboxProcessor>>());

            var claimed = await processor.ProcessBatchAsync(CancellationToken.None);
            Assert.True(claimed >= 5);

            foreach (var recipient in recipients)
            {
                var snapshot = Assert.Single(await helpers.GetEmailOutboxSnapshotsAsync(recipient));
                Assert.Equal(EmailOutboxStatus.Sent, snapshot.Status);
                Assert.Equal(1, fixture.Factory.EmailSender.GetSentCount(recipient));
            }
        }
        finally
        {
            fixture.Factory.EmailSender.DeliveryDelay = TimeSpan.Zero;
        }
    }

    [Fact]
    public async Task Outbox_StaleClaimIdCannotOverwriteNewerClaim()
    {
        var recipient = NewEmail();
        var id = Guid.NewGuid();
        var staleClaimId = Guid.NewGuid();
        var currentClaimId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        using (var scope = fixture.Factory!.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompass.Api.Data.AICompassDbContext>();
            db.EmailOutboxMessages.Add(new EmailOutboxMessage
            {
                Id = id,
                Recipient = recipient,
                MessageType = "ClaimTest",
                ProtectedPayload = "protected-payload",
                Status = EmailOutboxStatus.Processing,
                AttemptCount = 2,
                CreatedAt = now.AddMinutes(-10),
                NextAttemptAt = now.AddMinutes(-10),
                ProcessingStartedAt = now,
                ClaimId = currentClaimId,
            });
            await db.SaveChangesAsync();

            var store = scope.ServiceProvider.GetRequiredService<EmailOutboxStore>();
            Assert.Equal(0, await store.MarkSentAsync(id, staleClaimId, now, CancellationToken.None));
            Assert.Equal(0, await store.MarkFailedOrRetryAsync(
                new ClaimedEmailOutboxMessage(id, recipient, "ClaimTest", "protected-payload", 2, staleClaimId),
                3, now, TimeSpan.FromSeconds(10), "stale", CancellationToken.None));
            Assert.Equal(0, await store.MarkPermanentFailedAsync(id, staleClaimId, now, "stale", CancellationToken.None));

            var row = await db.EmailOutboxMessages.AsNoTracking().SingleAsync(m => m.Id == id);
            Assert.Equal(EmailOutboxStatus.Processing, row.Status);
            Assert.Equal(currentClaimId, row.ClaimId);
        }
    }

    [Fact]
    public async Task Outbox_PermanentFailureMarksFailedImmediatelyWithoutRetrying()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        var recipient = NewEmail();
        var futureAt = DateTimeOffset.UtcNow.AddMinutes(5);

        using (var scope = fixture.Factory!.Services.CreateScope())
        {
            var queue = scope.ServiceProvider.GetRequiredService<EmailOutboxQueue>();
            await queue.EnqueueAsync(
                new EmailMessage(recipient, "Permanent Fail", "Plain text"),
                "PermanentFailTest",
                futureAt,
                CancellationToken.None);
        }

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var sp = scope.ServiceProvider;
            var processor = new EmailOutboxProcessor(
                sp.GetRequiredService<EmailOutboxStore>(),
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<EmailOutboxQueue>(),
                new SmtpEmailSender(Microsoft.Extensions.Options.Options.Create(new SmtpOptions())),
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<EmailOutboxOptions>>(),
                new FixedTimeProvider(futureAt.AddMinutes(1)),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<EmailOutboxProcessor>>());

            await processor.ProcessBatchAsync(CancellationToken.None);
        }

        var snapshot = Assert.Single(await helpers.GetEmailOutboxSnapshotsAsync(recipient));
        Assert.Equal(EmailOutboxStatus.Failed, snapshot.Status);
        Assert.Equal(1, snapshot.AttemptCount);
        Assert.NotNull(snapshot.CompletedAt);

        using var verifyScope = fixture.Factory.Services.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<AICompass.Api.Data.AICompassDbContext>();
        var row = await db.EmailOutboxMessages.AsNoTracking().SingleAsync(m => m.Id == snapshot.Id);
        Assert.Contains("EmailDeliveryNotConfiguredException", row.LastErrorSummary);
    }

    [Fact]
    public async Task Outbox_UnexpectedInvalidOperationExceptionIsNotSwallowedAsRetryableSmtpFailure()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        var recipient = NewEmail();
        var futureAt = DateTimeOffset.UtcNow.AddMinutes(5);

        using (var scope = fixture.Factory!.Services.CreateScope())
        {
            var queue = scope.ServiceProvider.GetRequiredService<EmailOutboxQueue>();
            await queue.EnqueueAsync(
                new EmailMessage(recipient, "Unexpected Error", "Plain text"),
                "UnexpectedErrorTest",
                futureAt,
                CancellationToken.None);
        }

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var sp = scope.ServiceProvider;
            var processor = new EmailOutboxProcessor(
                sp.GetRequiredService<EmailOutboxStore>(),
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredService<EmailOutboxQueue>(),
                new ThrowingEmailSender(new InvalidOperationException("Unexpected application state.")),
                sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<EmailOutboxOptions>>(),
                new FixedTimeProvider(futureAt.AddMinutes(1)),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<EmailOutboxProcessor>>());

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                processor.ProcessBatchAsync(CancellationToken.None));
        }

        var snapshot = Assert.Single(await helpers.GetEmailOutboxSnapshotsAsync(recipient));
        Assert.Equal(EmailOutboxStatus.Processing, snapshot.Status);
        Assert.Equal(1, snapshot.AttemptCount);
    }

    private static readonly string RegistrationPassword = IntegrationTestHelpers.CreateValidPassword();
    private const string GenericRegistrationMessage = "If the address can receive email, confirmation instructions will be sent.";
    private const string GenericRegistrationJson = "{\"message\":\"If the address can receive email, confirmation instructions will be sent.\"}";

    private static string NewEmail() => $"verify-{Guid.NewGuid():N}@integration.test";

    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email, string name = "Verified Integration User") =>
        client.PostAsJsonAsync("/api/auth/register", new
        {
            FullName = name,
            Email = email,
            Password = RegistrationPassword,
        });

    private static Task<HttpResponseMessage> ConfirmAsync(HttpClient client, ConfirmationRequest request) =>
        client.PostAsJsonAsync("/api/auth/confirm-email", request);

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password) =>
        client.PostAsJsonAsync("/api/auth/login", new { Email = email, Password = password });

    private static async Task<HttpResponseMessage> SendPreflightAsync(
        HttpClient client,
        string path,
        string method,
        string requestedHeaders,
        string origin = IntegrationTestApplicationFactory.AllowedOrigin)
    {
        var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", method);
        request.Headers.Add("Access-Control-Request-Headers", requestedHeaders);
        return await client.SendAsync(request);
    }

    private static ConfirmationRequest ReadConfirmationRequest(EmailMessage message)
    {
        var fragment = ExtractConfirmationUri(message).Fragment.TrimStart('#');
        var fields = fragment.Split('&').Select(part => part.Split('=', 2))
            .ToDictionary(pair => Uri.UnescapeDataString(pair[0]), pair => Uri.UnescapeDataString(pair[1]));
        return new ConfirmationRequest(fields["userId"], fields["token"]);
    }

    private static Uri ExtractConfirmationUri(EmailMessage message)
    {
        var marker = message.TextBody.Split("https://", StringSplitOptions.None)
            .Skip(1).Select(value => "https://" + value.Split('\r', '\n')[0]).First();
        return new Uri(marker);
    }

    private static async Task<EmailOutboxSnapshot> WaitForOutboxAsync(
        IntegrationTestHelpers helpers,
        string email,
        Func<EmailOutboxSnapshot, bool> predicate)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var row = (await helpers.GetEmailOutboxSnapshotsAsync(email)).SingleOrDefault();
            if (row is not null && predicate(row)) return row;
            await Task.Delay(50);
        }
        throw new TimeoutException("The integration-test outbox did not reach the expected state.");
    }

    private sealed record RegistrationBody(string Message);
    private sealed record ConfirmationRequest(string UserId, string Token);
    private sealed record LoginBody(string AccessToken);

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class ThrowingEmailSender(Exception exception) : IEmailSender
    {
        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken) =>
            Task.FromException(exception);
    }
}
