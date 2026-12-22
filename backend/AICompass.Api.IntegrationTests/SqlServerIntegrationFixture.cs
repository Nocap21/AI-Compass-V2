using System.Security.Cryptography;
using AICompass.Api.Authorization;
using AICompass.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.MsSql;
using Xunit;

namespace AICompass.Api.IntegrationTests;

/// <summary>Owns exactly one uniquely named disposable SQL Server container per test collection.</summary>
public sealed class SqlServerIntegrationFixture : IAsyncLifetime
{
    public const string DatabaseNamePrefix = "AICompass_IntegrationTests_";
    public const string ContainerOptInVariable = "AICOMPASS_IT_START_SQLSERVER";
    public const string MigrationOptInVariable = "AICOMPASS_IT_APPLY_MIGRATIONS";

    private readonly string runId = Guid.NewGuid().ToString("N");
    private MsSqlContainer? container;
    private string? connectionString;

    public SqlServerIntegrationFixture()
    {
        DatabaseName = DatabaseNamePrefix + runId;
        ContainerName = "aicompass-integration-" + runId;
    }

    public string DatabaseName { get; }
    public string ContainerName { get; }
    public string? Endpoint { get; private set; }
    public bool IsEnabled { get; private set; }
    public bool IsContainerStarted { get; private set; }
    public bool IsMigrated { get; private set; }
    public string ConnectionString => connectionString ?? throw new InvalidOperationException(
        "The isolated test SQL Server has not been started with explicit opt-in.");

    public async Task InitializeAsync()
    {
        // Check both exact gates before constructing a Testcontainers builder or container.
        if (!AreBothOptInsEnabled())
        {
            return;
        }

        try
        {
            var ownedContainer = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-CU14-ubuntu-22.04")
                .WithName(ContainerName)
                .WithDatabase(DatabaseName)
                .WithPassword(CreateContainerPassword())
                .Build();
            container = ownedContainer;
            await ownedContainer.StartAsync();
            var candidate = ownedContainer.GetConnectionString();
            var expectedEndpoint = $"{ownedContainer.Hostname},{ownedContainer.GetMappedPublicPort(1433)}";
            ValidateOwnedDatabase(candidate, DatabaseName, expectedEndpoint);
            Endpoint = expectedEndpoint;
            connectionString = candidate;
            IsContainerStarted = true;
            await ApplyMigrationsAsync(candidate);
            IsMigrated = true;
            IsEnabled = true;
        }
        catch
        {
            connectionString = null;
            IsMigrated = false;
            IsEnabled = false;
            IsContainerStarted = false;
            if (container is not null)
            {
                await container.DisposeAsync();
                container = null;
            }
            throw;
        }
    }

    public async Task ProvisionRolesAsync(IServiceProvider services)
    {
        if (!IsEnabled || !IsMigrated)
            throw new InvalidOperationException("Test roles can only be provisioned after the opted-in database migration.");

        using var scope = services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var roleName in new[] { ApplicationRoles.User, ApplicationRoles.Admin })
        {
            if (await roleManager.RoleExistsAsync(roleName)) continue;
            var result = await roleManager.CreateAsync(new IdentityRole(roleName));
            if (!result.Succeeded)
                throw new InvalidOperationException($"Could not provision test role '{roleName}'.");
        }
    }

    public async Task DisposeAsync()
    {
        connectionString = null;
        IsEnabled = false;
        IsMigrated = false;
        IsContainerStarted = false;
        Endpoint = null;
        if (container is not null)
        {
            await container.DisposeAsync();
            container = null;
        }
    }

    public static void ValidateOwnedDatabase(string value, string expectedDatabaseName, string expectedEndpoint)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException("An isolated test database connection string is required.");

        var builder = new SqlConnectionStringBuilder(value);
        var databaseName = builder.InitialCatalog;
        var hasOwnedName = databaseName.StartsWith(DatabaseNamePrefix, StringComparison.Ordinal) &&
                           Guid.TryParseExact(databaseName[DatabaseNamePrefix.Length..], "N", out _);
        if (!hasOwnedName ||
            string.Equals(databaseName, "AICompassDb", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(databaseName, expectedDatabaseName, StringComparison.Ordinal) ||
            !string.Equals(NormalizeEndpoint(builder.DataSource), NormalizeEndpoint(expectedEndpoint), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The SQL connection does not target this fixture's uniquely named database and container endpoint.");
        }
    }

    private static string NormalizeEndpoint(string endpoint) => endpoint.Trim().TrimStart(',');
    internal static bool AreBothOptInsEnabled() =>
        IsOptedIn(Environment.GetEnvironmentVariable(ContainerOptInVariable)) &&
        IsOptedIn(Environment.GetEnvironmentVariable(MigrationOptInVariable));

    private static bool IsOptedIn(string? value) => string.Equals(value, "1", StringComparison.Ordinal);
    private static string CreateContainerPassword() => "Aa9!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    private static async Task ApplyMigrationsAsync(string testConnectionString)
    {
        var options = new DbContextOptionsBuilder<AICompassDbContext>().UseSqlServer(testConnectionString).Options;
        await using var dbContext = new AICompassDbContext(options);
        await dbContext.Database.MigrateAsync();
    }
}
