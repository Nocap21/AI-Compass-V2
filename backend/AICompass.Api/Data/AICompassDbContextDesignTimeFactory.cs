using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AICompass.Api.Data;

/// <summary>
/// Supplies model-only SQL Server options to EF Core tooling without loading application configuration.
/// The placeholder connection string is never opened by this factory.
/// </summary>
public sealed class AICompassDbContextDesignTimeFactory : IDesignTimeDbContextFactory<AICompassDbContext>
{
    private const string ModelOnlyConnectionString =
        "Server=localhost;Database=AICompass_EFDesignTimeOnly;Integrated Security=True;TrustServerCertificate=True;";

    public AICompassDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AICompassDbContext>()
            .UseSqlServer(ModelOnlyConnectionString)
            .Options;

        return new AICompassDbContext(options);
    }
}
