using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using AICompass.Api.Authentication;
using AICompass.Api.Authorization;
using AICompass.Api.Contracts;
using AICompass.Api.Configuration;
using AICompass.Api.Controllers;
using AICompass.Api.Models;
using AICompass.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class JwtAuthenticationTests
{
    private static readonly DateTimeOffset FixedNow = DateTimeOffset.UtcNow.AddMinutes(-1);

    [Fact]
    public async Task AccessTokenIssuer_CreatesValidTokenWithApprovedClaimsAndLifetime()
    {
        var options = CreateOptions();
        var user = new ApplicationUser { Id = "user-123", Email = "ada@example.com" };
        var userManager = new TestUserManager(["User", "Admin"]);
        var issuer = new AccessTokenIssuer(userManager, Options.Create(options), new FixedTimeProvider(FixedNow));

        var issued = await issuer.IssueAsync(user);
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var token = handler.ReadJwtToken(issued.Token);

        Assert.Equal(options.Issuer, token.Issuer);
        Assert.Equal([options.Audience], token.Audiences);
        Assert.Equal(SecurityAlgorithms.HmacSha256, token.Header.Alg);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(FixedNow.ToUnixTimeSeconds()).UtcDateTime, token.ValidFrom);
        var expectedExpiresAt = FixedNow.AddMinutes(15);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(expectedExpiresAt.ToUnixTimeSeconds()).UtcDateTime, token.ValidTo);
        Assert.Equal(TimeSpan.FromMinutes(15), issued.ExpiresAt - issued.IssuedAt);
        Assert.Equal("user-123", token.Claims.Single(claim => claim.Type == JwtRegisteredClaimNames.Sub).Value);
        Assert.Equal("ada@example.com", token.Claims.Single(claim => claim.Type == JwtRegisteredClaimNames.Email).Value);
        Assert.Equal(["Admin", "User"], token.Claims
            .Where(claim => claim.Type == JwtClaimTypes.Role)
            .Select(claim => claim.Value)
            .Order(StringComparer.Ordinal));

        var principal = ValidateToken(issued.Token, options);
        Assert.Equal("user-123", principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value);
        Assert.Equal("ada@example.com", principal.FindFirst(JwtRegisteredClaimNames.Email)?.Value);
        Assert.True(principal.IsInRole("User"));
        Assert.True(principal.IsInRole("Admin"));
    }

    [Fact]
    public void JwtOptionsValidator_RequiresApprovedValuesAndAtLeast256BitBase64Key()
    {
        var validator = new JwtOptionsValidator();
        Assert.True(validator.Validate(JwtOptions.SectionName, CreateOptions()).Succeeded);

        var missingKey = CreateOptions();
        missingKey.SigningKey = string.Empty;
        var missingKeyResult = validator.Validate(JwtOptions.SectionName, missingKey);
        Assert.False(missingKeyResult.Succeeded);
        Assert.Contains(missingKeyResult.Failures ?? [], failure => failure.Contains("is required", StringComparison.Ordinal));

        var invalid = CreateOptions();
        invalid.SigningKey = Convert.ToBase64String(new byte[16]);

        var result = validator.Validate(JwtOptions.SectionName, invalid);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Failures ?? [], failure => failure.Contains("at least 32", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AuthorizationPolicies_RequireTheirApprovedRoles()
    {
        using var services = new ServiceCollection()
            .AddApplicationAuthorization()
            .BuildServiceProvider();
        var policyProvider = services.GetRequiredService<IAuthorizationPolicyProvider>();

        var userPolicy = await policyProvider.GetPolicyAsync(ApplicationPolicies.User);
        var adminPolicy = await policyProvider.GetPolicyAsync(ApplicationPolicies.Admin);

        Assert.Contains(userPolicy!.Requirements.OfType<RolesAuthorizationRequirement>(), requirement =>
            requirement.AllowedRoles.Contains(ApplicationRoles.User));
        Assert.Contains(adminPolicy!.Requirements.OfType<RolesAuthorizationRequirement>(), requirement =>
            requirement.AllowedRoles.Contains(ApplicationRoles.Admin));
        Assert.Contains(userPolicy.Requirements, requirement => requirement is DenyAnonymousAuthorizationRequirement);
        Assert.Contains(adminPolicy.Requirements, requirement => requirement is DenyAnonymousAuthorizationRequirement);
    }

    [Fact]
    public void BearerValidation_RejectsIncorrectSignature()
    {
        var token = CreateSignedToken(CreateOptions());
        var differentKeyOptions = CreateOptions(Enumerable.Range(100, 32).Select(value => (byte)value).ToArray());

        Assert.ThrowsAny<SecurityTokenInvalidSignatureException>(() => ValidateToken(token, differentKeyOptions));
    }

    [Fact]
    public void BearerValidation_RejectsIncorrectIssuer()
    {
        var token = CreateSignedToken(CreateOptions(), issuer: "Unapproved.Issuer");

        Assert.Throws<SecurityTokenInvalidIssuerException>(() => ValidateToken(token, CreateOptions()));
    }

    [Fact]
    public void BearerValidation_RejectsIncorrectAudience()
    {
        var token = CreateSignedToken(CreateOptions(), audience: "Unapproved.Client");

        Assert.Throws<SecurityTokenInvalidAudienceException>(() => ValidateToken(token, CreateOptions()));
    }

    [Fact]
    public async Task BearerValidation_RejectsTokenAfterConfiguredLifetime()
    {
        var options = CreateOptions();
        var expiredIssuer = new AccessTokenIssuer(
            new TestUserManager(["User"]),
            Options.Create(options),
            new FixedTimeProvider(DateTimeOffset.UtcNow.AddMinutes(-16)));

        var issued = await expiredIssuer.IssueAsync(new ApplicationUser { Id = "user-123", Email = "ada@example.com" });

        Assert.Throws<SecurityTokenExpiredException>(() => ValidateToken(issued.Token, options));
    }

    [Fact]
    public void Me_RequiresAuthorizationAndReturnsOnlySafeAuthenticatedClaims()
    {
        var method = typeof(AuthController).GetMethod(nameof(AuthController.Me))!;
        Assert.NotNull(method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AuthorizeAttribute), inherit: true).SingleOrDefault());

        var anonymousController = CreateController(new ClaimsPrincipal(new ClaimsIdentity()));
        Assert.IsType<UnauthorizedResult>(anonymousController.Me().Result);

        var authenticatedPrincipal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(JwtRegisteredClaimNames.Sub, "user-123"),
            new Claim(JwtRegisteredClaimNames.Email, "ada@example.com"),
            new Claim(JwtClaimTypes.Role, "User"),
        ], "Bearer"));
        var authenticatedController = CreateController(authenticatedPrincipal);

        var response = Assert.IsType<CurrentUserResponse>(Assert.IsType<OkObjectResult>(authenticatedController.Me().Result).Value);
        Assert.Equal("user-123", response.UserId);
        Assert.Equal("ada@example.com", response.Email);
        Assert.Equal(["User"], response.Roles);
        Assert.DoesNotContain("Token", typeof(CurrentUserResponse).GetProperties().Select(property => property.Name));
    }

    private static JwtOptions CreateOptions(byte[]? keyBytes = null) => new()
    {
        Issuer = JwtOptionsValidator.ApprovedIssuer,
        Audience = JwtOptionsValidator.ApprovedAudience,
        AccessTokenLifetimeMinutes = JwtOptionsValidator.ApprovedAccessTokenLifetimeMinutes,
        SigningKey = Convert.ToBase64String(keyBytes ?? Enumerable.Range(0, 32).Select(value => (byte)(value + 1)).ToArray()),
    };

    private static ClaimsPrincipal ValidateToken(string token, JwtOptions options)
    {
        var bearerOptions = new JwtBearerOptions();
        new JwtBearerOptionsSetup(Options.Create(options)).Configure(JwtBearerDefaults.AuthenticationScheme, bearerOptions);
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        return handler.ValidateToken(token, bearerOptions.TokenValidationParameters, out _);
    }

    private static string CreateSignedToken(JwtOptions options, string? issuer = null, string? audience = null)
    {
        var key = new SymmetricSecurityKey(Convert.FromBase64String(options.SigningKey));
        var token = new JwtSecurityToken(
            issuer: issuer ?? options.Issuer,
            audience: audience ?? options.Audience,
            claims: [new Claim(JwtRegisteredClaimNames.Sub, "user-123")],
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static AuthController CreateController(ClaimsPrincipal principal)
    {
        var controller = new AuthController(
            new TestUserManager([]),
            NullLogger<AuthController>.Instance,
            null!,
            null!,
            null!,
            null!,
            null!,
            Options.Create(new RefreshTokenCookieOptions()),
            null!)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = principal },
            },
        };
        return controller;
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TestUserManager(IList<string> roles) : UserManager<ApplicationUser>(
        new UnusedUserStore(),
        Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
        new PasswordHasher<ApplicationUser>(),
        Array.Empty<IUserValidator<ApplicationUser>>(),
        Array.Empty<IPasswordValidator<ApplicationUser>>(),
        new UpperInvariantLookupNormalizer(),
        new IdentityErrorDescriber(),
        new ServiceCollection().BuildServiceProvider(),
        NullLogger<UserManager<ApplicationUser>>.Instance)
    {
        public override Task<IList<string>> GetRolesAsync(ApplicationUser user) => Task.FromResult(roles);
    }

    private sealed class TestRoleManager : RoleManager<IdentityRole>
    {
        public TestRoleManager()
            : base(
                new UnusedRoleStore(),
                Array.Empty<IRoleValidator<IdentityRole>>(),
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                NullLogger<RoleManager<IdentityRole>>.Instance)
        {
        }
    }

    private sealed class UnusedRoleStore : IRoleStore<IdentityRole>
    {
        public Task<IdentityResult> CreateAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> UpdateAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> DeleteAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityRole?> FindByIdAsync(string roleId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityRole?> FindByNameAsync(string normalizedRoleName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string> GetRoleIdAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetRoleNameAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetRoleNameAsync(IdentityRole role, string? roleName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetNormalizedRoleNameAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetNormalizedRoleNameAsync(IdentityRole role, string? normalizedName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class UnusedUserStore : IUserStore<ApplicationUser>
    {
        public Task<IdentityResult> CreateAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> UpdateAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> DeleteAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ApplicationUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ApplicationUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetNormalizedUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string> GetUserIdAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetNormalizedUserNameAsync(ApplicationUser user, string? normalizedName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetUserNameAsync(ApplicationUser user, string? userName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public void Dispose() { }
    }
}
