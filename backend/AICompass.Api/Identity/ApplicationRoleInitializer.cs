using AICompass.Api.Authorization;
using Microsoft.AspNetCore.Identity;

namespace AICompass.Api.Identity;

public static class ApplicationRoleInitializer
{
    private static readonly string[] RequiredRoles =
    [
        ApplicationRoles.User,
        ApplicationRoles.Admin,
    ];

    /// <summary>
    /// Idempotently ensures the application's built-in roles exist without altering existing roles or assignments.
    /// </summary>
    public static async Task EnsureRolesAsync(
        IServiceProvider serviceProvider,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        await using var scope = serviceProvider.CreateAsyncScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        foreach (var roleName in RequiredRoles)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (await roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var result = await roleManager.CreateAsync(new IdentityRole(roleName));
            if (result.Succeeded)
            {
                continue;
            }

            if (result.Errors.Any(e => e.Code == "DuplicateRoleName") &&
                await roleManager.RoleExistsAsync(roleName))
            {
                continue;
            }

            var errorCodes = string.Join(", ", result.Errors.Select(e => e.Code));
            throw new InvalidOperationException(
                $"Failed to initialize required role '{roleName}' ({errorCodes}).");
        }
    }
}
