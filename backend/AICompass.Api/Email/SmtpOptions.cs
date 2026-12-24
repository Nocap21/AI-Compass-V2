using Microsoft.Extensions.Options;
using MimeKit;

namespace AICompass.Api.Email;

public enum SmtpSecurityMode
{
    Auto = 0,
    StartTls = 1,
    ImplicitTls = 2,
    None = 3,
}

public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";

    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    public SmtpSecurityMode SecurityMode { get; set; } = SmtpSecurityMode.StartTls;

    public string? Username { get; set; }

    public string? Password { get; set; }

    public string? FromAddress { get; set; }

    public string FromDisplayName { get; set; } = "AI Compass";

    public int TimeoutMilliseconds { get; set; } = 15_000;

    public bool HasAnySetting =>
        !string.IsNullOrWhiteSpace(Host) ||
        !string.IsNullOrWhiteSpace(FromAddress) ||
        !string.IsNullOrWhiteSpace(Username) ||
        !string.IsNullOrWhiteSpace(Password);

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host) &&
        !string.IsNullOrWhiteSpace(FromAddress) &&
        MailboxAddress.TryParse(FromAddress.Trim(), out _) &&
        Port is > 0 and <= 65535 &&
        TimeoutMilliseconds is > 0 and <= 300_000 &&
        Enum.IsDefined(SecurityMode) &&
        string.IsNullOrWhiteSpace(Username) == string.IsNullOrWhiteSpace(Password);
}

public sealed class SmtpOptionsValidator : IValidateOptions<SmtpOptions>
{
    public ValidateOptionsResult Validate(string? name, SmtpOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Allow SMTP to remain intentionally unconfigured in development/testing.
        if (!options.HasAnySetting)
        {
            return ValidateOptionsResult.Success;
        }

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(options.Host))
        {
            errors.Add("Smtp:Host is required when SMTP settings are configured.");
        }

        if (string.IsNullOrWhiteSpace(options.FromAddress) ||
            !MailboxAddress.TryParse(options.FromAddress.Trim(), out _))
        {
            errors.Add("Smtp:FromAddress must be a valid email address.");
        }

        if (options.Port is <= 0 or > 65535)
        {
            errors.Add("Smtp:Port must be between 1 and 65535.");
        }

        if (options.TimeoutMilliseconds is <= 0 or > 300_000)
        {
            errors.Add("Smtp:TimeoutMilliseconds must be between 1 and 300000.");
        }

        if (!Enum.IsDefined(options.SecurityMode))
        {
            errors.Add("Smtp:SecurityMode must be Auto, StartTls, ImplicitTls, or None.");
        }

        var hasUsername = !string.IsNullOrWhiteSpace(options.Username);
        var hasPassword = !string.IsNullOrWhiteSpace(options.Password);
        if (hasUsername != hasPassword)
        {
            errors.Add("Smtp:Username and Smtp:Password must both be provided together or both omitted.");
        }

        return errors.Count > 0
            ? ValidateOptionsResult.Fail(errors)
            : ValidateOptionsResult.Success;
    }
}
