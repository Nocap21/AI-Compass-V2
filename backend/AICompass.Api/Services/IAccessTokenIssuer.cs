using AICompass.Api.Models;

namespace AICompass.Api.Services;

public interface IAccessTokenIssuer
{
    Task<IssuedAccessToken> IssueAsync(ApplicationUser user, CancellationToken cancellationToken = default);

    Task<IssuedAccessToken> IssueAsync(
        ApplicationUser user,
        IReadOnlyList<string> roles,
        CancellationToken cancellationToken = default);
}

public sealed record IssuedAccessToken(string Token, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt);
