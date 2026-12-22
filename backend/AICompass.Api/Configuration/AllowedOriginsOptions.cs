namespace AICompass.Api.Configuration;

public sealed class AllowedOriginsOptions
{
    public const string SectionName = "AllowedOrigins";
    public const string CorsPolicyName = "TrustedFrontendOrigins";

    public string[] Origins { get; set; } = [];
}
