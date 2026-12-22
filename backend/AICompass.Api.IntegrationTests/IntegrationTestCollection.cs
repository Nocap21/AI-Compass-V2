using Xunit;

namespace AICompass.Api.IntegrationTests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class IntegrationTestCollection : ICollectionFixture<IntegrationTestCollectionFixture>
{
    public const string Name = "SQL Server authentication integration tests";
}

public sealed class IntegrationTestCollectionFixture : IAsyncLifetime
{
    public SqlServerIntegrationFixture Database { get; } = new();
    public IntegrationTestApplicationFactory? Factory { get; private set; }

    public async Task InitializeAsync()
    {
        if (!SqlServerIntegrationFixture.AreBothOptInsEnabled()) return;
        await Database.InitializeAsync();
        if (!Database.IsEnabled) return;

        try
        {
            Factory = new IntegrationTestApplicationFactory(Database);
            // Start the real host, then provision the test-only roles after migrations.
            Factory.StartHostWithIsolatedConfiguration();
            await Database.ProvisionRolesAsync(Factory.Services);
        }
        catch
        {
            if (Factory is not null) await Factory.DisposeAsync();
            Factory = null;
            await Database.DisposeAsync();
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null) await Factory.DisposeAsync();
        await Database.DisposeAsync();
    }
}
