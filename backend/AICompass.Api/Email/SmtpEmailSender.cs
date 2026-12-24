using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace AICompass.Api.Email;

internal interface IMailKitSmtpSession : IDisposable
{
    int Timeout { get; set; }
    Task ConnectAsync(string host, int port, SecureSocketOptions options, CancellationToken cancellationToken);
    Task AuthenticateAsync(string userName, string password, CancellationToken cancellationToken);
    Task SendAsync(MimeMessage message, CancellationToken cancellationToken);
    Task DisconnectAsync(bool quit, CancellationToken cancellationToken);
}

public sealed class SmtpEmailSender : IEmailSender
{
    private readonly IOptions<SmtpOptions> options;
    private readonly Func<IMailKitSmtpSession> sessionFactory;

    public SmtpEmailSender(IOptions<SmtpOptions> options)
        : this(options, static () => new MailKitSmtpSession())
    {
    }

    internal SmtpEmailSender(IOptions<SmtpOptions> options, Func<IMailKitSmtpSession> sessionFactory)
    {
        this.options = options;
        this.sessionFactory = sessionFactory;
    }

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        var settings = options.Value;
        if (!settings.IsConfigured)
        {
            throw new EmailDeliveryNotConfiguredException();
        }

        if (!MailboxAddress.TryParse(settings.FromAddress!.Trim(), out var fromAddress))
        {
            throw new FormatException("Configured SMTP FromAddress is not a valid email address.");
        }

        if (string.IsNullOrWhiteSpace(message.To) || !MailboxAddress.TryParse(message.To.Trim(), out var toAddress))
        {
            throw new FormatException("Recipient email address is not valid.");
        }

        var mimeMessage = new MimeMessage();
        var displayName = string.IsNullOrWhiteSpace(settings.FromDisplayName) ? string.Empty : settings.FromDisplayName.Trim();
        mimeMessage.From.Add(new MailboxAddress(displayName, fromAddress.Address));
        mimeMessage.To.Add(toAddress);
        mimeMessage.Subject = message.Subject;

        var bodyBuilder = new BodyBuilder
        {
            TextBody = message.TextBody,
        };
        if (!string.IsNullOrWhiteSpace(message.HtmlBody))
        {
            bodyBuilder.HtmlBody = message.HtmlBody;
        }
        mimeMessage.Body = bodyBuilder.ToMessageBody();

        using var client = sessionFactory();
        client.Timeout = settings.TimeoutMilliseconds > 0 ? settings.TimeoutMilliseconds : 15_000;

        var secureSocketOptions = MapSecurityMode(settings.SecurityMode);
        await client.ConnectAsync(settings.Host!.Trim(), settings.Port, secureSocketOptions, cancellationToken);

        if (!string.IsNullOrWhiteSpace(settings.Username))
        {
            await client.AuthenticateAsync(settings.Username.Trim(), settings.Password ?? string.Empty, cancellationToken);
        }

        await client.SendAsync(mimeMessage, cancellationToken);
        await client.DisconnectAsync(quit: true, cancellationToken);
    }

    internal static SecureSocketOptions MapSecurityMode(SmtpSecurityMode mode) =>
        mode switch
        {
            SmtpSecurityMode.StartTls => SecureSocketOptions.StartTls,
            SmtpSecurityMode.ImplicitTls => SecureSocketOptions.SslOnConnect,
            SmtpSecurityMode.Auto => SecureSocketOptions.Auto,
            SmtpSecurityMode.None => SecureSocketOptions.None,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported SMTP security mode."),
        };

    private sealed class MailKitSmtpSession : IMailKitSmtpSession
    {
        private readonly SmtpClient client = new();

        public int Timeout
        {
            get => client.Timeout;
            set => client.Timeout = value;
        }

        public Task ConnectAsync(string host, int port, SecureSocketOptions options, CancellationToken cancellationToken) =>
            client.ConnectAsync(host, port, options, cancellationToken);

        public Task AuthenticateAsync(string userName, string password, CancellationToken cancellationToken) =>
            client.AuthenticateAsync(userName, password, cancellationToken);

        public Task SendAsync(MimeMessage message, CancellationToken cancellationToken) =>
            client.SendAsync(new SendRequest(message), cancellationToken);

        public Task DisconnectAsync(bool quit, CancellationToken cancellationToken) =>
            client.DisconnectAsync(quit, cancellationToken);

        public void Dispose() => client.Dispose();
    }
}
