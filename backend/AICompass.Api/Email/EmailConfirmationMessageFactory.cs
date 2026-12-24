using System.Net;
using System.Text;
using AICompass.Api.Configuration;
using AICompass.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace AICompass.Api.Email;

public interface IEmailConfirmationMessageFactory
{
    Task<EmailMessage> CreateAsync(ApplicationUser user);
}

public sealed class EmailConfirmationMessageFactory(
    UserManager<ApplicationUser> userManager,
    IOptions<AllowedOriginsOptions> allowedOrigins) : IEmailConfirmationMessageFactory
{
    public async Task<EmailMessage> CreateAsync(ApplicationUser user)
    {
        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        var frontendOrigin = allowedOrigins.Value.Origins.FirstOrDefault()
            ?? throw new InvalidOperationException("A trusted frontend origin is required to build the confirmation link.");
        var link = new UriBuilder(frontendOrigin)
        {
            Path = "/confirm-email",
            Fragment = $"userId={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(token)}",
        }.Uri.AbsoluteUri;

        var textBody = new StringBuilder()
            .AppendLine("Confirm your AI Compass account by opening this link:")
            .AppendLine()
            .Append(link)
            .AppendLine()
            .AppendLine()
            .AppendLine("If you did not request this account, you can ignore this message.")
            .ToString();

        var encodedLink = WebUtility.HtmlEncode(link);
        var htmlBody = $"""
            <p>Confirm your AI Compass account by opening this link:</p>
            <p><a href="{encodedLink}">Confirm your email address</a></p>
            <p>If the button does not work, copy and paste this URL into your browser:</p>
            <p>{encodedLink}</p>
            <p>If you did not request this account, you can ignore this message.</p>
            """;

        return new EmailMessage(user.Email!, "Confirm your AI Compass account", textBody, htmlBody);
    }
}
