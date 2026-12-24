using Microsoft.Extensions.Primitives;
using Microsoft.Net.Http.Headers;

namespace AICompass.Api.Security;

public static class SecurityHeadersMiddlewareExtensions
{
    /// <summary>
    /// Enables HSTS outside Development and applies baseline security response headers.
    /// </summary>
    public static IApplicationBuilder UseApplicationSecurityHeaders(
        this IApplicationBuilder app,
        IWebHostEnvironment environment)
    {
        if (!environment.IsDevelopment())
        {
            app.UseHsts();
        }

        return app.Use(static (context, next) =>
        {
            var hstsHeader = context.Response.Headers.StrictTransportSecurity;

            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                if (!StringValues.IsNullOrEmpty(hstsHeader))
                {
                    headers.TryAdd(HeaderNames.StrictTransportSecurity, hstsHeader);
                }

                headers.TryAdd("X-Content-Type-Options", "nosniff");
                headers.TryAdd("X-Frame-Options", "DENY");
                headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
                headers.TryAdd("Content-Security-Policy", "frame-ancestors 'none'");
                return Task.CompletedTask;
            });

            return next();
        });
    }
}
