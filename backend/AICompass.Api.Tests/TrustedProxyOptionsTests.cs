using AICompass.Api.Configuration;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class TrustedProxyOptionsTests
{
    private readonly TrustedProxyOptionsValidator validator = new();

    [Fact]
    public void DisabledByDefault_IsValidWithoutProxies()
    {
        var result = validator.Validate(null, new TrustedProxyOptions());
        Assert.True(result.Succeeded);
    }

    [Fact]
    public void EnabledWithoutKnownProxiesOrNetworks_FailsValidation()
    {
        var result = validator.Validate(null, new TrustedProxyOptions { Enabled = true });
        Assert.True(result.Failed);
    }

    [Fact]
    public void InvalidIpOrCidrOrForwardLimit_FailsValidation()
    {
        Assert.True(validator.Validate(null, new TrustedProxyOptions { ForwardLimit = 0 }).Failed);
        Assert.True(validator.Validate(null, new TrustedProxyOptions { Enabled = true, KnownProxies = ["not-an-ip"] }).Failed);
        Assert.True(validator.Validate(null, new TrustedProxyOptions { Enabled = true, KnownNetworks = ["10.0.0.0/99"] }).Failed);
    }

    [Fact]
    public void ValidTrustedProxyAndCidr_SucceedsValidation()
    {
        var result = validator.Validate(null, new TrustedProxyOptions
        {
            Enabled = true,
            KnownProxies = ["10.0.0.10"],
            KnownNetworks = ["10.0.0.0/24"],
            ForwardLimit = 2,
        });
        Assert.True(result.Succeeded);
    }
}
