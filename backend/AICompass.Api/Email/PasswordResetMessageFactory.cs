using System.Net;
using System.Text;
using AICompass.Api.Configuration;
using AICompass.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace AICompass.Api.Email;

public interface IPasswordResetMessageFactory
{
    Task<EmailMessage> CreateAsync(ApplicationUser user);
}

public sealed class PasswordResetMessageFactory(
    UserManager<ApplicationUser> userManager,
    IOptions<AllowedOriginsOptions> allowedOrigins) : IPasswordResetMessageFactory
{
    public async Task<EmailMessage> CreateAsync(ApplicationUser user)
    {
        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var frontendOrigin = allowedOrigins.Value.Origins.FirstOrDefault()
            ?? throw new InvalidOperationException("A trusted frontend origin is required to build the password reset link.");
        var link = new UriBuilder(frontendOrigin)
        {
            Path = "/reset-password",
            Fragment = $"userId={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(token)}",
        }.Uri.AbsoluteUri;

        var textBody = new StringBuilder()
            .AppendLine("Reset your AI Compass password by opening this link:")
            .AppendLine()
            .Append(link)
            .AppendLine()
            .AppendLine()
            .AppendLine("If you did not request a password reset, you can ignore this message.")
            .ToString();

        var encodedLink = WebUtility.HtmlEncode(link);
        var htmlBody = $"""
            <p>Reset your AI Compass password by opening this link:</p>
            <p><a href="{encodedLink}">Reset your password</a></p>
            <p>If the button does not work, copy and paste this URL into your browser:</p>
            <p>{encodedLink}</p>
            <p>If you did not request a password reset, you can ignore this message.</p>
            """;

        return new EmailMessage(user.Email!, "Reset your AI Compass password", textBody, htmlBody);
    }
}
