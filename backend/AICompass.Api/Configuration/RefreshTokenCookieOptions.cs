namespace AICompass.Api.Configuration;

public sealed class RefreshTokenCookieOptions
{
    public const string SectionName = "RefreshTokenCookie";

    // Defaults to secure even in Development. A developer may explicitly disable it
    // for local HTTP testing; the controller always enforces Secure outside Development.
    public bool SecureInDevelopment { get; set; } = true;
}
