using Microsoft.AspNetCore.Authorization;

namespace AICompass.Api.Authorization;

public static class ApplicationAuthorizationExtensions
{
    public static IServiceCollection AddApplicationAuthorization(this IServiceCollection services)
    {
        services.AddAuthorization(options =>
        {
            options.AddPolicy(ApplicationPolicies.User, policy =>
                policy.RequireAuthenticatedUser().RequireRole(ApplicationRoles.User));
            options.AddPolicy(ApplicationPolicies.Admin, policy =>
                policy.RequireAuthenticatedUser().RequireRole(ApplicationRoles.Admin));
        });

        return services;
    }
}
