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

        var body = new StringBuilder()
            .AppendLine("Confirm your AI Compass account by opening this link:")
            .AppendLine()
            .Append(link)
            .AppendLine()
            .AppendLine()
            .AppendLine("If you did not request this account, you can ignore this message.")
            .ToString();
        return new EmailMessage(user.Email!, "Confirm your AI Compass account", body);
    }
}
