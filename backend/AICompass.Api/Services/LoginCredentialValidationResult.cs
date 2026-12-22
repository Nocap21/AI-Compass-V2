using AICompass.Api.Models;

namespace AICompass.Api.Services;

public sealed record LoginCredentialValidationResult(bool Succeeded, ApplicationUser? User)
{
    public static LoginCredentialValidationResult InvalidCredentials { get; } = new(false, null);

    public static LoginCredentialValidationResult Authenticated(ApplicationUser user) => new(true, user);
}
