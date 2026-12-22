using AICompass.Api.Models;
using Microsoft.AspNetCore.Identity;

namespace AICompass.Api.Services;

public interface ILoginCredentialValidationService
{
    Task<LoginCredentialValidationResult> ValidateAsync(string? email, string? password);
}

internal sealed class LoginCredentialValidationService(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager) : ILoginCredentialValidationService
{
    public async Task<LoginCredentialValidationResult> ValidateAsync(string? email, string? password)
    {
        if (string.IsNullOrWhiteSpace(email) || password is null)
        {
            return LoginCredentialValidationResult.InvalidCredentials;
        }

        var user = await userManager.FindByEmailAsync(email.Trim());
        if (user is null)
        {
            return LoginCredentialValidationResult.InvalidCredentials;
        }

        var signInResult = await signInManager.CheckPasswordSignInAsync(
            user,
            password,
            lockoutOnFailure: true);

        return signInResult.Succeeded
            ? LoginCredentialValidationResult.Authenticated(user)
            : LoginCredentialValidationResult.InvalidCredentials;
    }
}
