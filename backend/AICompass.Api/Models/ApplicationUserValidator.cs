using Microsoft.AspNetCore.Identity;

namespace AICompass.Api.Models;

public sealed class ApplicationUserValidator : IUserValidator<ApplicationUser>
{
    public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        ArgumentNullException.ThrowIfNull(user);

        var fullName = user.FullName?.Trim();
        if (string.IsNullOrWhiteSpace(fullName) || fullName.Length > ApplicationUser.FullNameMaxLength)
        {
            return Task.FromResult(IdentityResult.Failed(new IdentityError
            {
                Code = "InvalidFullName",
                Description = $"Full name is required and must be at most {ApplicationUser.FullNameMaxLength} characters.",
            }));
        }

        user.FullName = fullName;
        return Task.FromResult(IdentityResult.Success);
    }
}
