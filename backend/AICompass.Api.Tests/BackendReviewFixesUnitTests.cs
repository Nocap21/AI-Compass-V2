using System.ComponentModel.DataAnnotations;
using AICompass.Api.Authorization;
using AICompass.Api.Contracts;
using AICompass.Api.Identity;
using AICompass.Api.Models.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class BackendReviewFixesUnitTests
{
    [Fact]
    public async Task ApplicationRoleInitializer_CreatesRequiredRoles_AndIsIdempotent()
    {
        var roleStore = new InMemoryRoleStore();
        var services = new ServiceCollection();
        services.AddSingleton(roleStore);
        services.AddSingleton<IRoleStore<IdentityRole>>(roleStore);
        services.AddSingleton<ILookupNormalizer, UpperInvariantLookupNormalizer>();
        services.AddSingleton(new RoleManager<IdentityRole>(
            roleStore,
            [new RoleValidator<IdentityRole>()],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            NullLogger<RoleManager<IdentityRole>>.Instance));

        await using var provider = services.BuildServiceProvider();

        await ApplicationRoleInitializer.EnsureRolesAsync(provider);

        Assert.Contains(roleStore.Roles, r => r.Name == ApplicationRoles.User);
        Assert.Contains(roleStore.Roles, r => r.Name == ApplicationRoles.Admin);
        Assert.Equal(2, roleStore.CreateCallCount);

        // Second invocation must be a no-op.
        await ApplicationRoleInitializer.EnsureRolesAsync(provider);
        Assert.Equal(2, roleStore.CreateCallCount);
    }

    [Fact]
    public async Task ApplicationRoleInitializer_HandlesDuplicateRoleNameRace()
    {
        var roleStore = new InMemoryRoleStore { SimulateRaceOnFirstCreate = true };
        var services = new ServiceCollection();
        services.AddSingleton<IRoleStore<IdentityRole>>(roleStore);
        services.AddSingleton(new RoleManager<IdentityRole>(
            roleStore,
            [new RoleValidator<IdentityRole>()],
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            NullLogger<RoleManager<IdentityRole>>.Instance));

        await using var provider = services.BuildServiceProvider();

        await ApplicationRoleInitializer.EnsureRolesAsync(provider);

        Assert.Contains(roleStore.Roles, r => r.Name == ApplicationRoles.User);
        Assert.Contains(roleStore.Roles, r => r.Name == ApplicationRoles.Admin);
    }

    [Fact]
    public void RequestContracts_EnforceFieldBounds()
    {
        var invalidSourceIdQuery = new AdminAcquisitionJobListQuery { SourceId = 0 };
        Assert.False(Validator.TryValidateObject(invalidSourceIdQuery, new ValidationContext(invalidSourceIdQuery), [], validateAllProperties: true));

        var oversizedConfig = new AdminAcquisitionSourceRequest
        {
            Name = "Source",
            SourceType = ToolSourceType.Rss,
            BaseUrl = "https://example.test/feed.xml",
            ConfigurationJson = new string('x', 16_385),
        };
        Assert.False(Validator.TryValidateObject(oversizedConfig, new ValidationContext(oversizedConfig), [], validateAllProperties: true));
    }

    private sealed class InMemoryRoleStore : IRoleStore<IdentityRole>
    {
        public List<IdentityRole> Roles { get; } = [];
        public int CreateCallCount { get; private set; }
        public bool SimulateRaceOnFirstCreate { get; init; }
        private bool raceTriggered;

        public Task<IdentityResult> CreateAsync(IdentityRole role, CancellationToken cancellationToken)
        {
            CreateCallCount++;
            if (SimulateRaceOnFirstCreate && !raceTriggered)
            {
                raceTriggered = true;
                Roles.Add(new IdentityRole(role.Name!) { NormalizedName = role.NormalizedName });
                return Task.FromResult(IdentityResult.Failed(new IdentityError { Code = "DuplicateRoleName" }));
            }

            Roles.Add(role);
            return Task.FromResult(IdentityResult.Success);
        }

        public Task<IdentityResult> UpdateAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(IdentityResult.Success);

        public Task<IdentityResult> DeleteAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(IdentityResult.Success);

        public Task<IdentityRole?> FindByIdAsync(string roleId, CancellationToken cancellationToken) =>
            Task.FromResult(Roles.SingleOrDefault(r => r.Id == roleId));

        public Task<IdentityRole?> FindByNameAsync(string normalizedRoleName, CancellationToken cancellationToken) =>
            Task.FromResult(Roles.SingleOrDefault(r => r.NormalizedName == normalizedRoleName));

        public Task<string> GetRoleIdAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(role.Id);

        public Task<string?> GetRoleNameAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(role.Name);

        public Task SetRoleNameAsync(IdentityRole role, string? roleName, CancellationToken cancellationToken)
        {
            role.Name = roleName;
            return Task.CompletedTask;
        }

        public Task<string?> GetNormalizedRoleNameAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(role.NormalizedName);

        public Task SetNormalizedRoleNameAsync(IdentityRole role, string? normalizedName, CancellationToken cancellationToken)
        {
            role.NormalizedName = normalizedName;
            return Task.CompletedTask;
        }

        public void Dispose() { }
    }
}
