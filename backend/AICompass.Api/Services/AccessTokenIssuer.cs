using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using AICompass.Api.Authentication;
using AICompass.Api.Configuration;
using AICompass.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace AICompass.Api.Services;

public sealed class AccessTokenIssuer(
    UserManager<ApplicationUser> userManager,
    IOptions<JwtOptions> jwtOptions,
    TimeProvider timeProvider) : IAccessTokenIssuer
{
    public async Task<IssuedAccessToken> IssueAsync(
        ApplicationUser user,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        cancellationToken.ThrowIfCancellationRequested();
        var roles = await userManager.GetRolesAsync(user);
        cancellationToken.ThrowIfCancellationRequested();
        return await IssueAsync(user, roles.ToArray(), cancellationToken);
    }

    public Task<IssuedAccessToken> IssueAsync(
        ApplicationUser user,
        IReadOnlyList<string> roles,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(roles);
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(user.Id) || string.IsNullOrWhiteSpace(user.Email))
        {
            throw new InvalidOperationException("An access token requires a user identifier and email address.");
        }

        var settings = jwtOptions.Value;

        var issuedAt = timeProvider.GetUtcNow();
        var expiresAt = issuedAt.AddMinutes(settings.AccessTokenLifetimeMinutes);
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
        };
        claims.AddRange(roles.Select(role => new Claim(JwtClaimTypes.Role, role)));

        var key = new SymmetricSecurityKey(Convert.FromBase64String(settings.SigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var securityToken = new JwtSecurityToken(
            issuer: settings.Issuer,
            audience: settings.Audience,
            claims: claims,
            notBefore: issuedAt.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: credentials);

        return Task.FromResult(new IssuedAccessToken(new JwtSecurityTokenHandler().WriteToken(securityToken), issuedAt, expiresAt));
    }
}
