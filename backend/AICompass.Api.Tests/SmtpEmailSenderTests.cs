using System.Net.Sockets;
using System.Security.Cryptography;
using AICompass.Api.Data;
using AICompass.Api.Email;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MimeKit;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class SmtpEmailSenderTests
{
    [Fact]
    public void SmtpOptions_IsConfiguredRequiresValidHostFromAddressPortTimeoutAndCredentialConsistency()
    {
        Assert.False(new SmtpOptions().IsConfigured);
        Assert.False(new SmtpOptions { Host = "smtp.example.test" }.IsConfigured);
        Assert.False(new SmtpOptions { Host = "smtp.example.test", FromAddress = "no-reply@example.test", Port = 0 }.IsConfigured);
        Assert.False(new SmtpOptions { Host = "smtp.example.test", FromAddress = "invalid-email", Port = 587 }.IsConfigured);
        Assert.False(new SmtpOptions { Host = "smtp.example.test", FromAddress = "no-reply@example.test", Username = "user" }.IsConfigured);
        Assert.True(new SmtpOptions
        {
            Host = "smtp.example.test",
            FromAddress = "no-reply@example.test",
            Port = 587,
        }.IsConfigured);
    }

    [Fact]
    public void SmtpOptionsValidator_AllowsUnconfiguredAndRejectsPartialOrInvalidSettings()
    {
        var validator = new SmtpOptionsValidator();

        Assert.True(validator.Validate(null, new SmtpOptions()).Succeeded);

        var partial = validator.Validate(null, new SmtpOptions { Host = "smtp.example.test" });
        Assert.True(partial.Failed);

        var mismatchedAuth = validator.Validate(null, new SmtpOptions
        {
            Host = "smtp.example.test",
            FromAddress = "no-reply@example.test",
            Username = "user-only",
        });
        Assert.True(mismatchedAuth.Failed);

        var invalidPort = validator.Validate(null, new SmtpOptions
        {
            Host = "smtp.example.test",
            FromAddress = "no-reply@example.test",
            Port = 70000,
        });
        Assert.True(invalidPort.Failed);

        var valid = validator.Validate(null, new SmtpOptions
        {
            Host = "smtp.example.test",
            FromAddress = "no-reply@example.test",
            Port = 465,
            SecurityMode = SmtpSecurityMode.ImplicitTls,
            Username = "smtp-user",
            Password = "smtp-password",
            TimeoutMilliseconds = 10_000,
        });
        Assert.True(valid.Succeeded);
    }

    [Fact]
    public async Task SendAsync_ThrowsEmailDeliveryNotConfiguredException_WhenMissingSettings()
    {
        var sender = new SmtpEmailSender(Options.Create(new SmtpOptions()));
        var message = new EmailMessage("user@example.test", "Subject", "Plain text", "<p>Html</p>");

        await Assert.ThrowsAsync<EmailDeliveryNotConfiguredException>(() =>
            sender.SendAsync(message, CancellationToken.None));
    }

    [Fact]
    public async Task SendAsync_HonorsCancellationToken()
    {
        var sender = new SmtpEmailSender(Options.Create(new SmtpOptions
        {
            Host = "smtp.example.test",
            FromAddress = "no-reply@example.test",
            Port = 587,
        }));
        var message = new EmailMessage("user@example.test", "Subject", "Plain text");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            sender.SendAsync(message, cts.Token));
    }

    [Fact]
    public async Task SendAsync_RejectsInvalidRecipientAddress()
    {
        var sender = new SmtpEmailSender(Options.Create(new SmtpOptions
        {
            Host = "smtp.example.test",
            FromAddress = "no-reply@example.test",
            Port = 587,
        }));
        var message = new EmailMessage("not-an-email", "Subject", "Plain text");

        await Assert.ThrowsAsync<FormatException>(() =>
            sender.SendAsync(message, CancellationToken.None));
    }

    [Theory]
    [InlineData(SmtpSecurityMode.StartTls, 587, SecureSocketOptions.StartTls)]
    [InlineData(SmtpSecurityMode.ImplicitTls, 465, SecureSocketOptions.SslOnConnect)]
    [InlineData(SmtpSecurityMode.Auto, 587, SecureSocketOptions.Auto)]
    [InlineData(SmtpSecurityMode.None, 25, SecureSocketOptions.None)]
    public async Task SendAsync_UsesExpectedMailKitSecurityModeAuthenticatesAndDisconnects(
        SmtpSecurityMode mode,
        int port,
        SecureSocketOptions expectedSocketOptions)
    {
        var fakeClient = new FakeMailKitSmtpClient();
        var sender = new SmtpEmailSender(
            Options.Create(new SmtpOptions
            {
                Host = "smtp.example.test",
                Port = port,
                SecurityMode = mode,
                FromAddress = "no-reply@example.test",
                FromDisplayName = "AI Compass",
                Username = "smtp-user",
                Password = "smtp-password",
                TimeoutMilliseconds = 12_000,
            }),
            () => fakeClient);

        await sender.SendAsync(
            new EmailMessage("user@example.test", "Confirm", "Plain text", "<p>Html</p>"),
            CancellationToken.None);

        Assert.Equal("smtp.example.test", fakeClient.ConnectedHost);
        Assert.Equal(port, fakeClient.ConnectedPort);
        Assert.Equal(expectedSocketOptions, fakeClient.ConnectedOptions);
        Assert.Equal("smtp-user", fakeClient.AuthenticatedUser);
        Assert.Equal(12_000, fakeClient.Timeout);
        Assert.NotNull(fakeClient.SentMessage);
        Assert.Equal("Confirm", fakeClient.SentMessage!.Subject);
        Assert.True(fakeClient.DisconnectedQuit);
    }

    [Fact]
    public void RetryClassification_DistinguishesPermanentTransientAndProgrammingErrors()
    {
        using var activeCts = new CancellationTokenSource();
        using var hostCancelledCts = new CancellationTokenSource();
        hostCancelledCts.Cancel();

        Assert.True(EmailOutboxProcessor.IsPermanentFailure(new EmailDeliveryNotConfiguredException()));
        Assert.True(EmailOutboxProcessor.IsPermanentFailure(new FormatException("Invalid email")));
        Assert.True(EmailOutboxProcessor.IsPermanentFailure(new CryptographicException("Key missing")));
        Assert.True(EmailOutboxProcessor.IsPermanentFailure(new AuthenticationException("Bad credentials")));
        Assert.True(EmailOutboxProcessor.IsPermanentFailure(new SmtpCommandException(
            SmtpErrorCode.RecipientNotAccepted, SmtpStatusCode.MailboxUnavailable, "550")));

        Assert.True(EmailOutboxProcessor.IsTransientFailure(new TimeoutException(), activeCts.Token));
        Assert.True(EmailOutboxProcessor.IsTransientFailure(new IOException(), activeCts.Token));
        Assert.True(EmailOutboxProcessor.IsTransientFailure(new SocketException(), activeCts.Token));
        Assert.True(EmailOutboxProcessor.IsTransientFailure(new ServiceNotConnectedException(), activeCts.Token));
        Assert.True(EmailOutboxProcessor.IsTransientFailure(new ServiceNotAuthenticatedException(), activeCts.Token));
        Assert.True(EmailOutboxProcessor.IsTransientFailure(new SmtpProtocolException("Protocol reset"), activeCts.Token));
        Assert.True(EmailOutboxProcessor.IsTransientFailure(new OperationCanceledException(), activeCts.Token));
        Assert.False(EmailOutboxProcessor.IsTransientFailure(new OperationCanceledException(), hostCancelledCts.Token));
        Assert.True(EmailOutboxProcessor.IsTransientFailure(new SmtpCommandException(
            SmtpErrorCode.MessageNotAccepted, SmtpStatusCode.MailboxBusy, "450"), activeCts.Token));

        Assert.False(EmailOutboxProcessor.IsPermanentFailure(new InvalidOperationException("Unexpected state")));
        Assert.False(EmailOutboxProcessor.IsTransientFailure(new InvalidOperationException("Unexpected state"), activeCts.Token));
        Assert.False(EmailOutboxProcessor.IsPermanentFailure(new ArgumentNullException("message")));
        Assert.False(EmailOutboxProcessor.IsTransientFailure(new ArgumentNullException("message"), activeCts.Token));
        Assert.False(EmailOutboxProcessor.IsPermanentFailure(new NullReferenceException()));
        Assert.False(EmailOutboxProcessor.IsTransientFailure(new NullReferenceException(), activeCts.Token));
    }

    [Fact]
    public async Task EmailOutboxQueue_PreservesHtmlAndTextBodyThroughProtection()
    {
        var options = new DbContextOptionsBuilder<AICompassDbContext>()
            .UseSqlServer("Server=.;Database=Unused;Trusted_Connection=True;")
            .Options;
        await using var db = new AICompassDbContext(options);
        var protector = DataProtectionProvider.Create("SmtpEmailSenderTests");
        var queue = new EmailOutboxQueue(db, protector);

        var original = new EmailMessage(
            "user@example.test",
            "Confirm your AI Compass account",
            "Plain text link",
            "<p>HTML link</p>");

        var now = DateTimeOffset.UtcNow;
        try
        {
            await queue.EnqueueAsync(original, "EmailConfirmation", now, CancellationToken.None);
        }
        catch
        {
            // SaveChangesAsync fails without a live DB; the staged entity is still inspectable in ChangeTracker.
        }

        var staged = db.ChangeTracker.Entries<Models.EmailOutboxMessage>().Single().Entity;
        Assert.DoesNotContain("Plain text link", staged.ProtectedPayload, StringComparison.Ordinal);
        Assert.DoesNotContain("HTML link", staged.ProtectedPayload, StringComparison.Ordinal);

        var unprotected = queue.Unprotect(new ClaimedEmailOutboxMessage(
            staged.Id,
            staged.Recipient,
            staged.MessageType,
            staged.ProtectedPayload,
            1,
            Guid.NewGuid()));

        Assert.Equal(original.To, unprotected.To);
        Assert.Equal(original.Subject, unprotected.Subject);
        Assert.Equal(original.TextBody, unprotected.TextBody);
        Assert.Equal(original.HtmlBody, unprotected.HtmlBody);
    }

    private sealed class FakeMailKitSmtpClient : IMailKitSmtpSession
    {
        public int Timeout { get; set; }
        public string? ConnectedHost { get; private set; }
        public int ConnectedPort { get; private set; }
        public SecureSocketOptions ConnectedOptions { get; private set; }
        public string? AuthenticatedUser { get; private set; }
        public MimeMessage? SentMessage { get; private set; }
        public bool DisconnectedQuit { get; private set; }

        public Task ConnectAsync(
            string host,
            int port,
            SecureSocketOptions options,
            CancellationToken cancellationToken)
        {
            ConnectedHost = host;
            ConnectedPort = port;
            ConnectedOptions = options;
            return Task.CompletedTask;
        }

        public Task AuthenticateAsync(
            string userName,
            string password,
            CancellationToken cancellationToken)
        {
            AuthenticatedUser = userName;
            return Task.CompletedTask;
        }

        public Task SendAsync(MimeMessage message, CancellationToken cancellationToken)
        {
            SentMessage = message;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync(bool quit, CancellationToken cancellationToken)
        {
            DisconnectedQuit = quit;
            return Task.CompletedTask;
        }

        public void Dispose()
        {
        }
    }
}
