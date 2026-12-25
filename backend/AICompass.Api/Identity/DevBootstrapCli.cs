using System.Text;
using AICompass.Api.Authorization;
using AICompass.Api.Configuration;
using AICompass.Api.Models;
using AICompass.Api.Services.RefreshTokens;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace AICompass.Api.Identity;

public enum DevBootstrapCommandKind
{
    BootstrapAdmin,
    ConfirmEmailDev,
    ResetPasswordDev,
}

public sealed record DevBootstrapCommand(
    DevBootstrapCommandKind Kind,
    string? Email,
    bool PrintLinkOnly,
    string? ParseError = null);

public static class DevBootstrapCli
{
    public const string BootstrapAdminCommand = "bootstrap-admin";
    public const string ConfirmEmailCommand = "confirm-email-dev";
    public const string ResetPasswordCommand = "reset-password-dev";
    public const string PasswordResetRevocationReason = "PasswordReset";

    public static bool TryParseCommand(string[] args, out DevBootstrapCommand command)
    {
        if (args.Length == 0)
        {
            command = default!;
            return false;
        }

        DevBootstrapCommandKind kind;
        if (string.Equals(args[0], BootstrapAdminCommand, StringComparison.OrdinalIgnoreCase))
        {
            kind = DevBootstrapCommandKind.BootstrapAdmin;
        }
        else if (string.Equals(args[0], ConfirmEmailCommand, StringComparison.OrdinalIgnoreCase))
        {
            kind = DevBootstrapCommandKind.ConfirmEmailDev;
        }
        else if (string.Equals(args[0], ResetPasswordCommand, StringComparison.OrdinalIgnoreCase))
        {
            kind = DevBootstrapCommandKind.ResetPasswordDev;
        }
        else
        {
            command = default!;
            return false;
        }

        string? email = null;
        var printLinkOnly = false;
        string? parseError = null;

        for (var i = 1; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.Equals(arg, "--email", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    parseError = "Missing value for --email.";
                    break;
                }

                email = args[++i].Trim();
            }
            else if (arg.StartsWith("--email=", StringComparison.OrdinalIgnoreCase))
            {
                var value = arg["--email=".Length..].Trim();
                if (string.IsNullOrWhiteSpace(value))
                {
                    parseError = "Missing value for --email.";
                    break;
                }

                email = value;
            }
            else if (kind == DevBootstrapCommandKind.ConfirmEmailDev &&
                     string.Equals(arg, "--link", StringComparison.OrdinalIgnoreCase))
            {
                printLinkOnly = true;
            }
            else if (kind == DevBootstrapCommandKind.ResetPasswordDev &&
                     (string.Equals(arg, "--password", StringComparison.OrdinalIgnoreCase) ||
                      arg.StartsWith("--password=", StringComparison.OrdinalIgnoreCase)))
            {
                parseError = "Password must not be provided as a command-line argument. You will be prompted securely.";
                break;
            }
            else
            {
                parseError = $"Unrecognized argument '{arg}'.";
                break;
            }
        }

        if (parseError is null && string.IsNullOrWhiteSpace(email))
        {
            parseError = "An explicit --email <address> argument is required.";
        }

        command = new DevBootstrapCommand(kind, email, printLinkOnly, parseError);
        return true;
    }

    public static Task<int> ExecuteAsync(
        DevBootstrapCommand command,
        IServiceProvider services,
        bool isDevelopment,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken cancellationToken = default) =>
        ExecuteAsync(command, services, isDevelopment, stdout, stderr, promptSecret: null, cancellationToken);

    public static async Task<int> ExecuteAsync(
        DevBootstrapCommand command,
        IServiceProvider services,
        bool isDevelopment,
        TextWriter stdout,
        TextWriter stderr,
        Func<string, CancellationToken, Task<string?>>? promptSecret,
        CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            await stderr.WriteLineAsync("Operation cancelled.");
            return 1;
        }

        if (!isDevelopment)
        {
            await stderr.WriteLineAsync("Refused: development bootstrap commands are permitted only in the Development environment.");
            return 1;
        }

        if (!string.IsNullOrWhiteSpace(command.ParseError) || string.IsNullOrWhiteSpace(command.Email))
        {
            await stderr.WriteLineAsync(command.ParseError ?? "Invalid command arguments.");
            await WriteUsageAsync(command.Kind, stderr);
            return 1;
        }

        if (command.Kind == DevBootstrapCommandKind.BootstrapAdmin)
        {
            await ApplicationRoleInitializer.EnsureRolesAsync(services, cancellationToken);
        }

        await using var scope = services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

        return command.Kind switch
        {
            DevBootstrapCommandKind.BootstrapAdmin => await BootstrapAdminAsync(
                command.Email, userManager, roleManager, stdout, stderr),
            DevBootstrapCommandKind.ConfirmEmailDev => await ConfirmEmailDevAsync(
                command.Email, command.PrintLinkOnly, userManager, scope.ServiceProvider, stdout, stderr),
            DevBootstrapCommandKind.ResetPasswordDev => await ResetPasswordDevAsync(
                command.Email,
                userManager,
                scope.ServiceProvider.GetRequiredService<IRefreshTokenService>(),
                stdout,
                stderr,
                promptSecret,
                cancellationToken),
            _ => 1,
        };
    }

    private static async Task<int> BootstrapAdminAsync(
        string email,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager,
        TextWriter stdout,
        TextWriter stderr)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            await stderr.WriteLineAsync("Refused: no account exists for the specified email.");
            return 1;
        }

        if (!await roleManager.RoleExistsAsync(ApplicationRoles.Admin))
        {
            await stderr.WriteLineAsync("Refused: the Admin role is not provisioned in the database.");
            return 1;
        }

        var existingAdmins = await userManager.GetUsersInRoleAsync(ApplicationRoles.Admin);
        if (existingAdmins.Any(admin => string.Equals(admin.Id, user.Id, StringComparison.Ordinal)))
        {
            await stdout.WriteLineAsync(
                $"Account already holds the '{ApplicationRoles.Admin}' role (EmailConfirmed: {user.EmailConfirmed}). No changes were made.");
            return 0;
        }

        if (existingAdmins.Count > 0)
        {
            await stderr.WriteLineAsync(
                "Refused: an Admin account already exists. Only one initial Admin can be provisioned via bootstrap.");
            return 1;
        }

        var result = await userManager.AddToRoleAsync(user, ApplicationRoles.Admin);
        if (!result.Succeeded)
        {
            var errorCodes = string.Join(", ", result.Errors.Select(error => error.Code));
            await stderr.WriteLineAsync($"Failed to assign Admin role ({errorCodes}).");
            return 1;
        }

        await stdout.WriteLineAsync(
            $"Assigned '{ApplicationRoles.Admin}' role to existing account (EmailConfirmed: {user.EmailConfirmed}).");
        return 0;
    }

    private static async Task<int> ConfirmEmailDevAsync(
        string email,
        bool printLinkOnly,
        UserManager<ApplicationUser> userManager,
        IServiceProvider scopedServices,
        TextWriter stdout,
        TextWriter stderr)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            await stderr.WriteLineAsync("Refused: no account exists for the specified email.");
            return 1;
        }

        if (user.EmailConfirmed)
        {
            await stdout.WriteLineAsync("Account email is already confirmed. No changes were made.");
            return 0;
        }

        var token = await userManager.GenerateEmailConfirmationTokenAsync(user);
        if (printLinkOnly)
        {
            var allowedOrigins = scopedServices.GetService<IOptions<AllowedOriginsOptions>>()?.Value;
            var frontendOrigin = allowedOrigins?.Origins.FirstOrDefault();
            if (string.IsNullOrWhiteSpace(frontendOrigin))
            {
                await stderr.WriteLineAsync("Refused: AllowedOrigins:Origins does not configure a frontend origin.");
                return 1;
            }

            var link = new UriBuilder(frontendOrigin)
            {
                Path = "/confirm-email",
                Fragment = $"userId={Uri.EscapeDataString(user.Id)}&token={Uri.EscapeDataString(token)}",
            }.Uri.AbsoluteUri;

            await stdout.WriteLineAsync("Open this one-time Development confirmation link in your browser:");
            await stdout.WriteLineAsync(link);
            return 0;
        }

        var confirmResult = await userManager.ConfirmEmailAsync(user, token);
        if (!confirmResult.Succeeded)
        {
            var errorCodes = string.Join(", ", confirmResult.Errors.Select(error => error.Code));
            await stderr.WriteLineAsync($"Email confirmation failed ({errorCodes}).");
            return 1;
        }

        await stdout.WriteLineAsync("Account email confirmed via ASP.NET Core Identity confirmation token.");
        return 0;
    }

    private static async Task<int> ResetPasswordDevAsync(
        string email,
        UserManager<ApplicationUser> userManager,
        IRefreshTokenService refreshTokenService,
        TextWriter stdout,
        TextWriter stderr,
        Func<string, CancellationToken, Task<string?>>? promptSecret,
        CancellationToken cancellationToken)
    {
        var user = await userManager.FindByEmailAsync(email);
        if (user is null)
        {
            await stderr.WriteLineAsync("Refused: no account exists for the specified email.");
            return 1;
        }

        var interactiveConsole = promptSecret is null && !Console.IsInputRedirected;
        var previousTreatControlCAsInput = false;
        if (interactiveConsole)
        {
            previousTreatControlCAsInput = Console.TreatControlCAsInput;
            Console.TreatControlCAsInput = true;
        }

        string? newPassword;
        string? confirmPassword;
        try
        {
            var prompter = promptSecret ?? CreateConsolePrompter(stdout);

            newPassword = await prompter("New password: ", cancellationToken);
            if (newPassword is null)
            {
                await stderr.WriteLineAsync("Password reset cancelled. No changes were made.");
                return 1;
            }

            confirmPassword = await prompter("Confirm new password: ", cancellationToken);
            if (confirmPassword is null)
            {
                await stderr.WriteLineAsync("Password reset cancelled. No changes were made.");
                return 1;
            }
        }
        catch (OperationCanceledException)
        {
            await stderr.WriteLineAsync("Password reset cancelled. No changes were made.");
            return 1;
        }
        finally
        {
            if (interactiveConsole)
            {
                Console.TreatControlCAsInput = previousTreatControlCAsInput;
            }
        }

        if (string.IsNullOrEmpty(newPassword))
        {
            await stderr.WriteLineAsync("Password cannot be empty. No changes were made.");
            return 1;
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            await stderr.WriteLineAsync("Passwords do not match. No changes were made.");
            return 1;
        }

        var resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
        var result = await userManager.ResetPasswordAsync(user, resetToken, newPassword);
        if (!result.Succeeded)
        {
            await stderr.WriteLineAsync("Password reset failed validation:");
            foreach (var error in result.Errors)
            {
                await stderr.WriteLineAsync($"- {error.Description}");
            }

            return 1;
        }

        await refreshTokenService.RevokeAllForUserAsync(user.Id, PasswordResetRevocationReason, cancellationToken);
        await stdout.WriteLineAsync("Password reset completed via ASP.NET Core Identity.");
        return 0;
    }

    private static Func<string, CancellationToken, Task<string?>> CreateConsolePrompter(TextWriter stdout)
    {
        if (Console.IsInputRedirected)
        {
            return (prompt, token) => ReadRedirectedSecretAsync(prompt, stdout, Console.In, token);
        }

        var keyPrompter = new KeySequenceSecretPrompter(() => Console.ReadKey(intercept: true));
        return (prompt, token) => keyPrompter.PromptAsync(prompt, stdout, token);
    }

    internal static async Task<string?> ReadRedirectedSecretAsync(
        string prompt,
        TextWriter stdout,
        TextReader stdin,
        CancellationToken cancellationToken)
    {
        await stdout.WriteAsync(prompt);
        await stdout.FlushAsync(cancellationToken);

        var redirected = await stdin.ReadLineAsync(cancellationToken);
        await stdout.WriteLineAsync();
        return redirected;
    }

    internal sealed class KeySequenceSecretPrompter(Func<ConsoleKeyInfo> readKey)
    {
        private bool skipLeadingLineFeed;

        public async Task<string?> PromptAsync(
            string prompt,
            TextWriter stdout,
            CancellationToken cancellationToken)
        {
            var (value, endedWithCarriageReturn) = await ReadSecretFromKeysAsync(
                prompt, stdout, readKey, skipLeadingLineFeed, cancellationToken);
            skipLeadingLineFeed = endedWithCarriageReturn;
            return value;
        }
    }

    internal static async Task<(string? Value, bool EndedWithCarriageReturn)> ReadSecretFromKeysAsync(
        string prompt,
        TextWriter stdout,
        Func<ConsoleKeyInfo> readKey,
        bool skipLeadingLineFeed,
        CancellationToken cancellationToken)
    {
        await stdout.WriteAsync(prompt);
        await stdout.FlushAsync(cancellationToken);

        var buffer = new StringBuilder();
        var atStart = true;
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var key = readKey();
                if (atStart && skipLeadingLineFeed && key.KeyChar == '\n')
                {
                    atStart = false;
                    continue;
                }

                atStart = false;

                if (IsEnterKey(key))
                {
                    await stdout.WriteLineAsync();
                    return (buffer.ToString(), key.KeyChar == '\r');
                }

                if (IsCancelKey(key))
                {
                    await stdout.WriteLineAsync();
                    return (null, false);
                }

                if (IsBackspaceKey(key))
                {
                    if (buffer.Length > 0)
                    {
                        buffer.Length--;
                    }

                    continue;
                }

                AppendIfPrintable(buffer, key);
            }
        }
        finally
        {
            buffer.Clear();
        }
    }

    private static bool IsEnterKey(ConsoleKeyInfo key) =>
        key.Key == ConsoleKey.Enter ||
        (key.KeyChar is '\r' or '\n' && !key.Modifiers.HasFlag(ConsoleModifiers.Control));

    private static bool IsCancelKey(ConsoleKeyInfo key) =>
        key.Key == ConsoleKey.Escape ||
        (key.Key == ConsoleKey.C &&
         (key.Modifiers & (ConsoleModifiers.Control | ConsoleModifiers.Alt)) == ConsoleModifiers.Control);

    private static bool IsBackspaceKey(ConsoleKeyInfo key) =>
        key.Key == ConsoleKey.Backspace || key.KeyChar is '\b' or '\x7f';

    private static void AppendIfPrintable(StringBuilder buffer, ConsoleKeyInfo key)
    {
        if (char.IsControl(key.KeyChar))
        {
            return;
        }

        var hasCtrl = key.Modifiers.HasFlag(ConsoleModifiers.Control);
        var hasAlt = key.Modifiers.HasFlag(ConsoleModifiers.Alt);
        // Ignore Ctrl+<key> and Alt+<key> shortcuts; allow AltGr (Control + Alt together on Windows).
        if (hasCtrl ^ hasAlt)
        {
            return;
        }

        buffer.Append(key.KeyChar);
    }

    private static Task WriteUsageAsync(DevBootstrapCommandKind kind, TextWriter stderr) =>
        kind switch
        {
            DevBootstrapCommandKind.BootstrapAdmin => stderr.WriteLineAsync(
                "Usage: dotnet run --project backend\\AICompass.Api\\AICompass.Api.csproj --launch-profile http -- bootstrap-admin --email <user@example.com>"),
            DevBootstrapCommandKind.ConfirmEmailDev => stderr.WriteLineAsync(
                "Usage: dotnet run --project backend\\AICompass.Api\\AICompass.Api.csproj --launch-profile http -- confirm-email-dev --email <user@example.com> [--link]"),
            DevBootstrapCommandKind.ResetPasswordDev => stderr.WriteLineAsync(
                "Usage: dotnet run --project backend\\AICompass.Api\\AICompass.Api.csproj --launch-profile http -- reset-password-dev --email <user@example.com>"),
            _ => Task.CompletedTask,
        };
}
