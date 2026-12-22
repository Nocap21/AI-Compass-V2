using AICompass.Api.Authorization;
using AICompass.Api.Identity;
using AICompass.Api.Models;
using AICompass.Api.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class IdentitySignInTests
{
    [Fact]
    public void IdentityRegistration_RegistersSignInManagerAndApprovedLockoutOptions()
    {
        using var host = IdentityTestHost.Create();

        Assert.NotNull(host.SignInManager);
        Assert.True(host.IdentityOptions.Lockout.AllowedForNewUsers);
        Assert.Equal(5, host.IdentityOptions.Lockout.MaxFailedAccessAttempts);
        Assert.Equal(TimeSpan.FromMinutes(15), host.IdentityOptions.Lockout.DefaultLockoutTimeSpan);
        Assert.True(host.IdentityOptions.User.RequireUniqueEmail);
        Assert.Equal(12, host.IdentityOptions.Password.RequiredLength);
    }

    [Fact]
    public async Task IdentityEnablesLockoutForNewUsersAndSignInLocksAfterFiveFailures()
    {
        using var host = IdentityTestHost.Create();
        var user = new ApplicationUser
        {
            Id = "new-user",
            UserName = "ada@example.com",
            Email = "ada@example.com",
            FullName = "Ada Lovelace",
            EmailConfirmed = true,
        };

        var creation = await host.UserManager.CreateAsync(user, "Valid!Password123");
        Assert.True(creation.Succeeded);
        Assert.True(user.LockoutEnabled);

        var wrongPasswordResults = new List<SignInResult>();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            wrongPasswordResults.Add(await host.SignInManager.CheckPasswordSignInAsync(
                user,
                "Wrong!Password123",
                lockoutOnFailure: true));
        }

        Assert.All(wrongPasswordResults.Take(4), result => Assert.False(result.IsLockedOut));
        Assert.True(wrongPasswordResults[4].IsLockedOut);
        Assert.NotNull(user.LockoutEnd);
        Assert.InRange(
            user.LockoutEnd.Value - DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(14),
            TimeSpan.FromMinutes(15));

        var correctPasswordWhileLocked = await host.SignInManager.CheckPasswordSignInAsync(
            user,
            "Valid!Password123",
            lockoutOnFailure: true);
        Assert.True(correctPasswordWhileLocked.IsLockedOut);
    }

    [Fact]
    public async Task CredentialValidation_KeepsUnknownAndIncorrectCredentialsGenericAndUsesLockoutFlow()
    {
        using var host = IdentityTestHost.Create();
        var user = new ApplicationUser
        {
            Id = "existing-user",
            UserName = "ada@example.com",
            Email = "ada@example.com",
            FullName = "Ada Lovelace",
            EmailConfirmed = true,
            LockoutEnabled = true,
        };
        host.Store.Seed(user, "Valid!Password123");
        var validator = new LoginCredentialValidationService(host.UserManager, host.SignInManager);

        var unknownEmail = await validator.ValidateAsync("missing@example.com", "Wrong!Password123");
        var wrongPassword = await validator.ValidateAsync("ada@example.com", "Wrong!Password123");
        var correctPassword = await validator.ValidateAsync(" ada@example.com ", "Valid!Password123");

        Assert.Same(LoginCredentialValidationResult.InvalidCredentials, unknownEmail);
        Assert.Same(LoginCredentialValidationResult.InvalidCredentials, wrongPassword);
        Assert.True(correctPassword.Succeeded);
        Assert.Same(user, correctPassword.User);
        Assert.Equal(0, user.AccessFailedCount);
    }
}

internal sealed class IdentityTestHost : IDisposable
{
    private readonly ServiceProvider serviceProvider;

    private IdentityTestHost(ServiceProvider serviceProvider, InMemoryIdentityStore store)
    {
        this.serviceProvider = serviceProvider;
        Store = store;
        UserManager = serviceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        SignInManager = serviceProvider.GetRequiredService<SignInManager<ApplicationUser>>();
        IdentityOptions = serviceProvider.GetRequiredService<IOptions<Microsoft.AspNetCore.Identity.IdentityOptions>>().Value;
    }

    public InMemoryIdentityStore Store { get; }

    public UserManager<ApplicationUser> UserManager { get; }

    public SignInManager<ApplicationUser> SignInManager { get; }

    public Microsoft.AspNetCore.Identity.IdentityOptions IdentityOptions { get; }

    public static IdentityTestHost Create()
    {
        var store = new InMemoryIdentityStore();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpContextAccessor();
        services.AddAuthentication();
        services.AddApplicationIdentity();
        services.AddSingleton<IUserStore<ApplicationUser>>(store);
        services.AddSingleton<IRoleStore<IdentityRole>, InMemoryRoleStore>();

        return new IdentityTestHost(services.BuildServiceProvider(), store);
    }

    public void Dispose() => serviceProvider.Dispose();
}

internal sealed class InMemoryIdentityStore :
    IUserStore<ApplicationUser>,
    IUserEmailStore<ApplicationUser>,
    IUserPasswordStore<ApplicationUser>,
    IUserLockoutStore<ApplicationUser>
{
    private ApplicationUser? user;

    public void Seed(ApplicationUser seededUser, string password)
    {
        user = seededUser;
        user.NormalizedUserName = Normalize(user.UserName);
        user.NormalizedEmail = Normalize(user.Email);
        user.PasswordHash = new PasswordHasher<ApplicationUser>().HashPassword(user, password);
    }

    public Task<IdentityResult> CreateAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        this.user = user;
        return Task.FromResult(IdentityResult.Success);
    }

    public Task<IdentityResult> UpdateAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        this.user = user;
        return Task.FromResult(IdentityResult.Success);
    }

    public Task<IdentityResult> DeleteAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        if (ReferenceEquals(this.user, user))
        {
            this.user = null;
        }

        return Task.FromResult(IdentityResult.Success);
    }

    public Task<ApplicationUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) =>
        Task.FromResult(user?.Id == userId ? user : null);

    public Task<ApplicationUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) =>
        Task.FromResult(user?.NormalizedUserName == normalizedUserName ? user : null);

    public Task<string?> GetNormalizedUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.NormalizedUserName);

    public Task SetNormalizedUserNameAsync(ApplicationUser user, string? normalizedName, CancellationToken cancellationToken)
    {
        user.NormalizedUserName = normalizedName;
        return Task.CompletedTask;
    }

    public Task<string> GetUserIdAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.Id);

    public Task<string?> GetUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.UserName);

    public Task SetUserNameAsync(ApplicationUser user, string? userName, CancellationToken cancellationToken)
    {
        user.UserName = userName;
        return Task.CompletedTask;
    }

    public Task SetEmailAsync(ApplicationUser user, string? email, CancellationToken cancellationToken)
    {
        user.Email = email;
        return Task.CompletedTask;
    }

    public Task<string?> GetEmailAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.Email);

    public Task<bool> GetEmailConfirmedAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.EmailConfirmed);

    public Task SetEmailConfirmedAsync(ApplicationUser user, bool confirmed, CancellationToken cancellationToken)
    {
        user.EmailConfirmed = confirmed;
        return Task.CompletedTask;
    }

    public Task<ApplicationUser?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken) =>
        Task.FromResult(user?.NormalizedEmail == normalizedEmail ? user : null);

    public Task<string?> GetNormalizedEmailAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.NormalizedEmail);

    public Task SetNormalizedEmailAsync(ApplicationUser user, string? normalizedEmail, CancellationToken cancellationToken)
    {
        user.NormalizedEmail = normalizedEmail;
        return Task.CompletedTask;
    }

    public Task SetPasswordHashAsync(ApplicationUser user, string? passwordHash, CancellationToken cancellationToken)
    {
        user.PasswordHash = passwordHash;
        return Task.CompletedTask;
    }

    public Task<string?> GetPasswordHashAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.PasswordHash);

    public Task<bool> HasPasswordAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.PasswordHash is not null);

    public Task<DateTimeOffset?> GetLockoutEndDateAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.LockoutEnd);

    public Task SetLockoutEndDateAsync(ApplicationUser user, DateTimeOffset? lockoutEnd, CancellationToken cancellationToken)
    {
        user.LockoutEnd = lockoutEnd;
        return Task.CompletedTask;
    }

    public Task<int> IncrementAccessFailedCountAsync(ApplicationUser user, CancellationToken cancellationToken) =>
        Task.FromResult(++user.AccessFailedCount);

    public Task ResetAccessFailedCountAsync(ApplicationUser user, CancellationToken cancellationToken)
    {
        user.AccessFailedCount = 0;
        return Task.CompletedTask;
    }

    public Task<int> GetAccessFailedCountAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.AccessFailedCount);

    public Task<bool> GetLockoutEnabledAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.LockoutEnabled);

    public Task SetLockoutEnabledAsync(ApplicationUser user, bool enabled, CancellationToken cancellationToken)
    {
        user.LockoutEnabled = enabled;
        return Task.CompletedTask;
    }

    public void Dispose() { }

    private static string? Normalize(string? value) => value?.ToUpperInvariant();
}

internal sealed class InMemoryRoleStore : IRoleStore<IdentityRole>
{
    public Task<IdentityResult> CreateAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IdentityResult> UpdateAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IdentityResult> DeleteAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IdentityRole?> FindByIdAsync(string roleId, CancellationToken cancellationToken) => Task.FromResult<IdentityRole?>(null);
    public Task<IdentityRole?> FindByNameAsync(string normalizedRoleName, CancellationToken cancellationToken) => Task.FromResult<IdentityRole?>(null);
    public Task<string> GetRoleIdAsync(IdentityRole role, CancellationToken cancellationToken) => Task.FromResult(role.Id);
    public Task<string?> GetRoleNameAsync(IdentityRole role, CancellationToken cancellationToken) => Task.FromResult(role.Name);
    public Task SetRoleNameAsync(IdentityRole role, string? roleName, CancellationToken cancellationToken)
    {
        role.Name = roleName;
        return Task.CompletedTask;
    }
    public Task<string?> GetNormalizedRoleNameAsync(IdentityRole role, CancellationToken cancellationToken) => Task.FromResult(role.NormalizedName);
    public Task SetNormalizedRoleNameAsync(IdentityRole role, string? normalizedName, CancellationToken cancellationToken)
    {
        role.NormalizedName = normalizedName;
        return Task.CompletedTask;
    }
    public void Dispose() { }
}
