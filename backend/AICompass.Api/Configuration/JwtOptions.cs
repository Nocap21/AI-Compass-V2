namespace AICompass.Api.Configuration;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    public int AccessTokenLifetimeMinutes { get; set; }

    // Base64-encoded cryptographically random key material. Never commit this value.
    public string SigningKey { get; set; } = string.Empty;
}
