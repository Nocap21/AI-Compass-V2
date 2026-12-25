using System.Net;
using Microsoft.Extensions.Options;

namespace AICompass.Api.Configuration;

public sealed class TrustedProxyOptionsValidator : IValidateOptions<TrustedProxyOptions>
{
    public ValidateOptionsResult Validate(string? name, TrustedProxyOptions options)
    {
        if (options.ForwardLimit is < 1 or > 10)
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{TrustedProxyOptions.SectionName}:ForwardLimit' must be between 1 and 10.");
        }

        foreach (var proxy in options.KnownProxies ?? [])
        {
            if (string.IsNullOrWhiteSpace(proxy) || !IPAddress.TryParse(proxy.Trim(), out _))
            {
                return ValidateOptionsResult.Fail(
                    $"Configuration '{TrustedProxyOptions.SectionName}:KnownProxies' contains an invalid IP address.");
            }
        }

        foreach (var network in options.KnownNetworks ?? [])
        {
            if (string.IsNullOrWhiteSpace(network) || !IPNetwork.TryParse(network.Trim(), out _))
            {
                return ValidateOptionsResult.Fail(
                    $"Configuration '{TrustedProxyOptions.SectionName}:KnownNetworks' contains an invalid CIDR network.");
            }
        }

        if (options.Enabled &&
            (options.KnownProxies is null || options.KnownProxies.Length == 0) &&
            (options.KnownNetworks is null || options.KnownNetworks.Length == 0))
        {
            return ValidateOptionsResult.Fail(
                $"Configuration '{TrustedProxyOptions.SectionName}' requires at least one entry in 'KnownProxies' or 'KnownNetworks' when 'Enabled' is true.");
        }

        return ValidateOptionsResult.Success;
    }
}
