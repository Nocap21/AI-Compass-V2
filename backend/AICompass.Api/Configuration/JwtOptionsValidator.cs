using Microsoft.Extensions.Options;

namespace AICompass.Api.Configuration;

public sealed class JwtOptionsValidator : IValidateOptions<JwtOptions>
{
    public const string ApprovedIssuer = "AICompass.Api";
    public const string ApprovedAudience = "AICompass.Client";
    public const int ApprovedAccessTokenLifetimeMinutes = 15;
    public const int MinimumSigningKeyBytes = 32;

    public ValidateOptionsResult Validate(string? name, JwtOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var failures = new List<string>();
        if (!string.Equals(options.Issuer, ApprovedIssuer, StringComparison.Ordinal))
        {
            failures.Add($"Jwt:Issuer must be '{ApprovedIssuer}'.");
        }

        if (!string.Equals(options.Audience, ApprovedAudience, StringComparison.Ordinal))
        {
            failures.Add($"Jwt:Audience must be '{ApprovedAudience}'.");
        }

        if (options.AccessTokenLifetimeMinutes != ApprovedAccessTokenLifetimeMinutes)
        {
            failures.Add($"Jwt:AccessTokenLifetimeMinutes must be {ApprovedAccessTokenLifetimeMinutes}.");
        }

        if (string.IsNullOrWhiteSpace(options.SigningKey))
        {
            failures.Add("Jwt:SigningKey is required and must be supplied outside source-controlled configuration.");
        }
        else
        {
            try
            {
                var keyBytes = Convert.FromBase64String(options.SigningKey);
                if (keyBytes.Length < MinimumSigningKeyBytes)
                {
                    failures.Add("Jwt:SigningKey must encode at least 32 cryptographically random bytes.");
                }
            }
            catch (FormatException)
            {
                failures.Add("Jwt:SigningKey must be valid Base64 encoding of cryptographically random key material.");
            }
        }

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }
}
