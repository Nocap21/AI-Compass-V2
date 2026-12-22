using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Builder;
using AICompass.Api.Configuration;
using Xunit;

namespace AICompass.Api.IntegrationTests;

public sealed class IntegrationTestApplicationFactoryTests
{
    [Fact]
    public void ApplyTestConfiguration_SuppliesSettingsBeforeStartupReadAndRemovesInheritedProviders()
    {
        var applicationBuilder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = "Testing",
        });
        applicationBuilder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AllowedOrigins:Origins:0"] = "https://production.example",
                ["AllowedOrigins:Origins:1"] = "https://staging.example",
                ["ConnectionStrings:DefaultConnection"] = "unsafe-connection-placeholder",
                ["InheritedOnly:Value"] = "must be removed",
            });

        var testSettings = IntegrationTestApplicationFactory.CreateTestSettings(
            "fixture-owned-test-connection-placeholder", "in-memory-test-signing-key-placeholder");
        IntegrationTestApplicationFactory.ApplyTestConfiguration(applicationBuilder.Configuration, testSettings);

        // This is the same configuration read performed in Program.cs before builder.Build().
        Assert.Equal("fixture-owned-test-connection-placeholder",
            applicationBuilder.Configuration.GetConnectionString("DefaultConnection"));
        var origins = applicationBuilder.Configuration.GetSection("AllowedOrigins:Origins")
            .GetChildren()
            .Select(child => child.Value ?? throw new InvalidOperationException("The test origin must have a value."))
            .ToArray();

        Assert.Equal([IntegrationTestApplicationFactory.AllowedOrigin], origins);
        Assert.Equal(JwtOptionsValidator.ApprovedIssuer, applicationBuilder.Configuration["Jwt:Issuer"]);
        Assert.Equal("in-memory-test-signing-key-placeholder", applicationBuilder.Configuration["Jwt:SigningKey"]);
        Assert.Null(applicationBuilder.Configuration["InheritedOnly:Value"]);
    }

    [Fact]
    public void ValidateOwnedDatabase_RejectsProductionDatabaseAndWrongEndpoint()
    {
        const string expectedName = SqlServerIntegrationFixture.DatabaseNamePrefix + "0123456789abcdef0123456789abcdef";
        const string expectedEndpoint = "localhost,14331";

        Assert.Throws<InvalidOperationException>(() => SqlServerIntegrationFixture.ValidateOwnedDatabase(
            "Server=localhost,14331;Database=AICompassDb;User Id=test;Password=placeholder;TrustServerCertificate=True",
            expectedName,
            expectedEndpoint));
        Assert.Throws<InvalidOperationException>(() => SqlServerIntegrationFixture.ValidateOwnedDatabase(
            $"Server=localhost,14332;Database={expectedName};User Id=test;Password=placeholder;TrustServerCertificate=True",
            expectedName,
            expectedEndpoint));
    }
}
