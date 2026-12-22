using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using AICompass.Api.Services;

namespace AICompass.Api.Configuration;

public sealed class AllowedOriginsOptionsValidator(IWebHostEnvironment environment) : IValidateOptions<AllowedOriginsOptions>
{
    public ValidateOptionsResult Validate(string? name, AllowedOriginsOptions options)
    {
        if (options.Origins is null || options.Origins.Length == 0)
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{AllowedOriginsOptions.SectionName}:Origins' must contain at least one exact HTTP or HTTPS origin.");
        }

        var canonicalOrigins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var origin in options.Origins)
        {
            if (!AllowedOriginValidator.TryNormalize(origin, out var canonicalOrigin))
            {
                return ValidateOptionsResult.Fail(
                    $"Configuration '{AllowedOriginsOptions.SectionName}:Origins' must contain exact origins without wildcards, paths, credentials, query strings, or fragments.");
            }

            if (!environment.IsDevelopment() && !canonicalOrigin.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return ValidateOptionsResult.Fail(
                    $"Configuration '{AllowedOriginsOptions.SectionName}:Origins' must use HTTPS outside Development.");
            }

            if (!canonicalOrigins.Add(canonicalOrigin))
            {
                return ValidateOptionsResult.Fail(
                    $"Configuration '{AllowedOriginsOptions.SectionName}:Origins' must not contain duplicate origins.");
            }
        }

        return ValidateOptionsResult.Success;
    }
}
