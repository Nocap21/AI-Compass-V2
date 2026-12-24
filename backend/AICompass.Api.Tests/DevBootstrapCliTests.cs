using System.Security.Claims;
using AICompass.Api.Authorization;
using AICompass.Api.Configuration;
using AICompass.Api.Contracts;
using AICompass.Api.Controllers;
using AICompass.Api.Identity;
using AICompass.Api.Models;
using AICompass.Api.Services;
using AICompass.Api.Services.RefreshTokens;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class DevBootstrapCliTests
{
    [Fact]
    public async Task BootstrapAdmin_AssignsAdminRoleToExistingAccount_WhenNoAdminExists()
    {
        using var host = BootstrapTestHost.Create();
        var user = host.SeedUser("dev@example.com", emailConfirmed: false, ApplicationRoles.User);

        Assert.True(DevBootstrapCli.TryParseCommand(["bootstrap-admin", "--email", "dev@example.com"], out var command));
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await DevBootstrapCli.ExecuteAsync(command, host.Services, isDevelopment: true, stdout, stderr);

        Assert.Equal(0, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.Contains("Assigned 'Admin' role", stdout.ToString(), StringComparison.Ordinal);
        Assert.True(await host.UserManager.IsInRoleAsync(user, ApplicationRoles.Admin));
        Assert.True(await host.UserManager.IsInRoleAsync(user, ApplicationRoles.User));
        Assert.False(user.EmailConfirmed);
    }

    [Fact]
    public async Task BootstrapAdmin_RefusesNonExistentAccount()
    {
        using var host = BootstrapTestHost.Create();

        Assert.True(DevBootstrapCli.TryParseCommand(["bootstrap-admin", "--email", "missing@example.com"], out var command));
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await DevBootstrapCli.ExecuteAsync(command, host.Services, isDevelopment: true, stdout, stderr);

        Assert.Equal(1, exitCode);
        Assert.Empty(stdout.ToString());
        Assert.Contains("no account exists", stderr.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BootstrapAdmin_RefusesSecondUser_WhenAnAdminAlreadyExists()
    {
        using var host = BootstrapTestHost.Create();
        host.SeedUser("first-admin@example.com", emailConfirmed: true, ApplicationRoles.User, ApplicationRoles.Admin);
        var secondUser = host.SeedUser("second@example.com", emailConfirmed: true, ApplicationRoles.User);

        Assert.True(DevBootstrapCli.TryParseCommand(["bootstrap-admin", "--email", "second@example.com"], out var command));
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await DevBootstrapCli.ExecuteAsync(command, host.Services, isDevelopment: true, stdout, stderr);

        Assert.Equal(1, exitCode);
        Assert.Empty(stdout.ToString());
        Assert.Contains("Admin account already exists", stderr.ToString(), StringComparison.Ordinal);
        Assert.False(await host.UserManager.IsInRoleAsync(secondUser, ApplicationRoles.Admin));
    }

    [Fact]
    public async Task BootstrapAdmin_IsIdempotent_WhenSameAccountAlreadyHasAdminRole()
    {
        using var host = BootstrapTestHost.Create();
        var adminUser = host.SeedUser("admin@example.com", emailConfirmed: false, ApplicationRoles.User, ApplicationRoles.Admin);
        var initialRoleAssignments = host.Store.AddToRoleCallCount;

        Assert.True(DevBootstrapCli.TryParseCommand(["bootstrap-admin", "--email", "admin@example.com"], out var command));
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await DevBootstrapCli.ExecuteAsync(command, host.Services, isDevelopment: true, stdout, stderr);

        Assert.Equal(0, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.Contains("already holds the 'Admin' role", stdout.ToString(), StringComparison.Ordinal);
        Assert.Equal(initialRoleAssignments, host.Store.AddToRoleCallCount);
        Assert.True(await host.UserManager.IsInRoleAsync(adminUser, ApplicationRoles.Admin));
    }

    [Theory]
    [InlineData("bootstrap-admin")]
    [InlineData("confirm-email-dev")]
    [InlineData("reset-password-dev")]
    public async Task BootstrapCommands_AreRejectedOutsideDevelopment(string verb)
    {
        using var host = BootstrapTestHost.Create();
        var user = host.SeedUser("dev@example.com", emailConfirmed: false, ApplicationRoles.User);
        var originalHash = user.PasswordHash;

        Assert.True(DevBootstrapCli.TryParseCommand([verb, "--email", "dev@example.com"], out var command));
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var prompted = false;

        var exitCode = await DevBootstrapCli.ExecuteAsync(
            command,
            host.Services,
            isDevelopment: false,
            stdout,
            stderr,
            (_, _) =>
            {
                prompted = true;
                return Task.FromResult<string?>("NewStrong!Pass123");
            });

        Assert.Equal(1, exitCode);
        Assert.Empty(stdout.ToString());
        Assert.Contains("only in the Development environment", stderr.ToString(), StringComparison.Ordinal);
        Assert.False(prompted);
        Assert.False(await host.UserManager.IsInRoleAsync(user, ApplicationRoles.Admin));
        Assert.False(user.EmailConfirmed);
        Assert.Equal(originalHash, user.PasswordHash);
    }

    [Fact]
    public async Task ConfirmEmailDev_CompletesConfirmationWithValidIdentityToken_AndIsIdempotent()
    {
        using var host = BootstrapTestHost.Create();
        var user = host.SeedUser("dev@example.com", emailConfirmed: false, ApplicationRoles.User);

        Assert.True(DevBootstrapCli.TryParseCommand(["confirm-email-dev", "--email", "dev@example.com"], out var command));
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await DevBootstrapCli.ExecuteAsync(command, host.Services, isDevelopment: true, stdout, stderr);

        Assert.Equal(0, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.True(user.EmailConfirmed);
        Assert.True(host.Store.ConfirmedViaIdentityToken);

        var repeatStdout = new StringWriter();
        var repeatStderr = new StringWriter();
        var repeatCode = await DevBootstrapCli.ExecuteAsync(command, host.Services, isDevelopment: true, repeatStdout, repeatStderr);

        Assert.Equal(0, repeatCode);
        Assert.Empty(repeatStderr.ToString());
        Assert.Contains("already confirmed", repeatStdout.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ConfirmEmailDev_WithLinkFlag_ProducesValidFragmentAcceptedByConfirmEmailEndpoint()
    {
        using var host = BootstrapTestHost.Create();
        var user = host.SeedUser("dev@example.com", emailConfirmed: false, ApplicationRoles.User);

        Assert.True(DevBootstrapCli.TryParseCommand(["confirm-email-dev", "--email", "dev@example.com", "--link"], out var command));
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await DevBootstrapCli.ExecuteAsync(command, host.Services, isDevelopment: true, stdout, stderr);

        Assert.Equal(0, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.False(user.EmailConfirmed);

        var outputLines = stdout.ToString().Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        var link = Assert.Single(outputLines, line => line.StartsWith("http://localhost:4200/confirm-email#", StringComparison.Ordinal));
        var fragment = new Uri(link).Fragment.TrimStart('#');
        var pairs = fragment.Split('&')
            .Select(part => part.Split('=', 2))
            .ToDictionary(parts => parts[0], parts => Uri.UnescapeDataString(parts[1]), StringComparer.Ordinal);

        Assert.Equal(user.Id, pairs["userId"]);
        var controller = CreateAuthController(host.UserManager, Environments.Production);
        var response = await controller.ConfirmEmail(new ConfirmEmailRequest
        {
            UserId = pairs["userId"],
            Token = pairs["token"],
        });

        Assert.IsType<OkObjectResult>(response);
        Assert.True(user.EmailConfirmed);
    }

    [Fact]
    public async Task ProductionConfirmationBehavior_RemainsUnchangedAndRequiresValidToken()
    {
        using var host = BootstrapTestHost.Create();
        var user = host.SeedUser("prod@example.com", emailConfirmed: false, ApplicationRoles.User);
        var controller = CreateAuthController(host.UserManager, Environments.Production);

        Assert.True(host.IdentityOptions.SignIn.RequireConfirmedEmail);

        var invalidResult = await controller.ConfirmEmail(new ConfirmEmailRequest
        {
            UserId = user.Id,
            Token = "invalid-token",
        });
        Assert.IsType<BadRequestObjectResult>(invalidResult);
        Assert.False(user.EmailConfirmed);

        var validToken = await host.UserManager.GenerateEmailConfirmationTokenAsync(user);
        var validResult = await controller.ConfirmEmail(new ConfirmEmailRequest
        {
            UserId = user.Id,
            Token = validToken,
        });
        Assert.IsType<OkObjectResult>(validResult);
        Assert.True(user.EmailConfirmed);

        var replayResult = await controller.ConfirmEmail(new ConfirmEmailRequest
        {
            UserId = user.Id,
            Token = validToken,
        });
        Assert.IsType<BadRequestObjectResult>(replayResult);
    }

    [Fact]
    public async Task ResetPasswordDev_ResetsPasswordViaIdentity_PreservingRolesEmailConfirmationAndProfile()
    {
        using var host = BootstrapTestHost.Create();
        var user = host.SeedUserWithPassword(
            "admin@example.com",
            emailConfirmed: true,
            "Old!Password1234",
            ApplicationRoles.User,
            ApplicationRoles.Admin);
        var originalStamp = user.SecurityStamp;

        Assert.True(DevBootstrapCli.TryParseCommand(["reset-password-dev", "--email", "admin@example.com"], out var command));
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        const string newPassword = "Recovered!Password5678";

        var exitCode = await DevBootstrapCli.ExecuteAsync(
            command,
            host.Services,
            isDevelopment: true,
            stdout,
            stderr,
            (_, _) => Task.FromResult<string?>(newPassword));

        Assert.Equal(0, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.Contains("Password reset completed", stdout.ToString(), StringComparison.Ordinal);
        Assert.True(await host.UserManager.CheckPasswordAsync(user, newPassword));
        Assert.False(await host.UserManager.CheckPasswordAsync(user, "Old!Password1234"));
        Assert.True(await host.UserManager.IsInRoleAsync(user, ApplicationRoles.Admin));
        Assert.True(await host.UserManager.IsInRoleAsync(user, ApplicationRoles.User));
        Assert.True(user.EmailConfirmed);
        Assert.Equal("Test User", user.FullName);
        Assert.Equal("admin@example.com", user.Email);
        Assert.NotEqual(originalStamp, user.SecurityStamp);
        Assert.DoesNotContain(newPassword, stdout.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("CfDJ", stdout.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(
            host.Logs,
            entry => entry.Contains(newPassword, StringComparison.Ordinal) ||
                     entry.Contains("CfDJ", StringComparison.Ordinal) ||
                     entry.Contains("token", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ResetPasswordDev_RefusesNonExistentAccount_WithoutPrompting()
    {
        using var host = BootstrapTestHost.Create();

        Assert.True(DevBootstrapCli.TryParseCommand(["reset-password-dev", "--email", "missing@example.com"], out var command));
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var prompted = false;

        var exitCode = await DevBootstrapCli.ExecuteAsync(
            command,
            host.Services,
            isDevelopment: true,
            stdout,
            stderr,
            (_, _) =>
            {
                prompted = true;
                return Task.FromResult<string?>("Valid!Password1234");
            });

        Assert.Equal(1, exitCode);
        Assert.Empty(stdout.ToString());
        Assert.Contains("no account exists", stderr.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.False(prompted);
    }

    [Fact]
    public async Task ResetPasswordDev_RejectsInvalidPasswordAndPreservesExistingHash()
    {
        using var host = BootstrapTestHost.Create();
        var user = host.SeedUserWithPassword(
            "admin@example.com",
            emailConfirmed: true,
            "Old!Password1234",
            ApplicationRoles.User,
            ApplicationRoles.Admin);

        Assert.True(DevBootstrapCli.TryParseCommand(["reset-password-dev", "--email", "admin@example.com"], out var command));
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await DevBootstrapCli.ExecuteAsync(
            command,
            host.Services,
            isDevelopment: true,
            stdout,
            stderr,
            (_, _) => Task.FromResult<string?>("weak"));

        Assert.Equal(1, exitCode);
        Assert.Empty(stdout.ToString());
        Assert.Contains("failed validation", stderr.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.True(await host.UserManager.CheckPasswordAsync(user, "Old!Password1234"));
        Assert.True(await host.UserManager.IsInRoleAsync(user, ApplicationRoles.Admin));
        Assert.True(user.EmailConfirmed);
    }

    [Fact]
    public async Task ResetPasswordDev_RevokesAllActiveRefreshFamiliesForTargetUserOnSuccess()
    {
        using var host = BootstrapTestHost.Create();
        var user = host.SeedUserWithPassword(
            "admin@example.com",
            emailConfirmed: true,
            "Old!Password1234",
            ApplicationRoles.User,
            ApplicationRoles.Admin);
        var otherUser = host.SeedUserWithPassword(
            "other@example.com",
            emailConfirmed: true,
            "Other!Password1234",
            ApplicationRoles.User);

        var targetFamily1 = await host.RefreshTokens.CreateFamilyAsync(user.Id);
        var targetFamily2 = await host.RefreshTokens.CreateFamilyAsync(user.Id);
        var otherUserFamily = await host.RefreshTokens.CreateFamilyAsync(otherUser.Id);

        Assert.True(DevBootstrapCli.TryParseCommand(["reset-password-dev", "--email", "admin@example.com"], out var command));
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await DevBootstrapCli.ExecuteAsync(
            command,
            host.Services,
            isDevelopment: true,
            stdout,
            stderr,
            (_, _) => Task.FromResult<string?>("New!StrongPassword123"));

        Assert.Equal(0, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.Equal(1, host.RefreshTokens.RevokeAllCalls);
        Assert.Equal(user.Id, host.RefreshTokens.LastRevokedUserId);
        Assert.Equal(DevBootstrapCli.PasswordResetRevocationReason, host.RefreshTokens.LastRevocationReason);
        Assert.False(host.RefreshTokens.IsFamilyActive(targetFamily1.FamilyId!.Value));
        Assert.False(host.RefreshTokens.IsFamilyActive(targetFamily2.FamilyId!.Value));
        Assert.True(host.RefreshTokens.IsFamilyActive(otherUserFamily.FamilyId!.Value));
    }

    [Fact]
    public async Task ResetPasswordDev_DoesNotRevokeActiveRefreshFamiliesWhenResetValidationFails()
    {
        using var host = BootstrapTestHost.Create();
        var user = host.SeedUserWithPassword(
            "admin@example.com",
            emailConfirmed: true,
            "Old!Password1234",
            ApplicationRoles.User,
            ApplicationRoles.Admin);
        var targetFamily = await host.RefreshTokens.CreateFamilyAsync(user.Id);

        Assert.True(DevBootstrapCli.TryParseCommand(["reset-password-dev", "--email", "admin@example.com"], out var command));
        var stdout = new StringWriter();
        var stderr = new StringWriter();

        var exitCode = await DevBootstrapCli.ExecuteAsync(
            command,
            host.Services,
            isDevelopment: true,
            stdout,
            stderr,
            (_, _) => Task.FromResult<string?>("weak"));

        Assert.Equal(1, exitCode);
        Assert.Equal(0, host.RefreshTokens.RevokeAllCalls);
        Assert.True(host.RefreshTokens.IsFamilyActive(targetFamily.FamilyId!.Value));
    }

    [Fact]
    public void ResetPasswordDev_RejectsPasswordAsCommandLineArgument()
    {
        Assert.True(DevBootstrapCli.TryParseCommand(
            ["reset-password-dev", "--email", "admin@example.com", "--password", "Inline!Pass123"],
            out var command));

        Assert.NotNull(command.ParseError);
        Assert.Contains("command-line argument", command.ParseError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ResetPasswordDev_HandlesCancellationAndMismatchedConfirmationSafely()
    {
        using var host = BootstrapTestHost.Create();
        var user = host.SeedUserWithPassword(
            "admin@example.com",
            emailConfirmed: true,
            "Old!Password1234",
            ApplicationRoles.Admin);

        Assert.True(DevBootstrapCli.TryParseCommand(["reset-password-dev", "--email", "admin@example.com"], out var command));

        var cancelStdout = new StringWriter();
        var cancelStderr = new StringWriter();
        var cancelCode = await DevBootstrapCli.ExecuteAsync(
            command,
            host.Services,
            isDevelopment: true,
            cancelStdout,
            cancelStderr,
            (_, _) => Task.FromResult<string?>(null));

        Assert.Equal(1, cancelCode);
        Assert.Contains("cancelled", cancelStderr.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.True(await host.UserManager.CheckPasswordAsync(user, "Old!Password1234"));

        var mismatchInputs = new Queue<string?>(["First!Password1234", "Second!Password1234"]);
        var mismatchStdout = new StringWriter();
        var mismatchStderr = new StringWriter();
        var mismatchCode = await DevBootstrapCli.ExecuteAsync(
            command,
            host.Services,
            isDevelopment: true,
            mismatchStdout,
            mismatchStderr,
            (_, _) => Task.FromResult(mismatchInputs.Dequeue()));

        Assert.Equal(1, mismatchCode);
        Assert.Contains("do not match", mismatchStderr.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.True(await host.UserManager.CheckPasswordAsync(user, "Old!Password1234"));
    }

    [Fact]
    public async Task ResetPasswordDev_KeySequencePrompt_HandlesTrailingLfAfterCrBackspaceAndShortcutKeys()
    {
        using var host = BootstrapTestHost.Create();
        var user = host.SeedUserWithPassword(
            "admin@example.com",
            emailConfirmed: true,
            "Old!Password1234",
            ApplicationRoles.User,
            ApplicationRoles.Admin);

        Assert.True(DevBootstrapCli.TryParseCommand(["reset-password-dev", "--email", "admin@example.com"], out var command));

        // Simulate:
        // Prompt 1: "Recovered!X" + Backspace + "Pass1234" + CRLF (CR then LF)
        // Prompt 2: Alt+X (shortcut ignored) + "Recovered!Pa" + VT DEL (\x7f) + "ass1234" + Enter
        var keys = new Queue<ConsoleKeyInfo>();
        EnqueueText(keys, "Recovered!X");
        keys.Enqueue(new ConsoleKeyInfo('\b', ConsoleKey.Backspace, false, false, false));
        EnqueueText(keys, "Pass1234");
        keys.Enqueue(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));
        keys.Enqueue(new ConsoleKeyInfo('\n', ConsoleKey.Enter, false, false, false));

        keys.Enqueue(new ConsoleKeyInfo('x', ConsoleKey.X, false, alt: true, control: false));
        EnqueueText(keys, "Recovered!Pa");
        keys.Enqueue(new ConsoleKeyInfo('\x7f', 0, false, false, false));
        EnqueueText(keys, "ass1234");
        keys.Enqueue(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var keyPrompter = new DevBootstrapCli.KeySequenceSecretPrompter(keys.Dequeue);

        var exitCode = await DevBootstrapCli.ExecuteAsync(
            command,
            host.Services,
            isDevelopment: true,
            stdout,
            stderr,
            (prompt, token) => keyPrompter.PromptAsync(prompt, stdout, token));

        Assert.Equal(0, exitCode);
        Assert.Empty(stderr.ToString());
        Assert.Empty(keys);
        Assert.Contains("New password: ", stdout.ToString(), StringComparison.Ordinal);
        Assert.Contains("Confirm new password: ", stdout.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Recovered!", stdout.ToString(), StringComparison.Ordinal);
        Assert.True(await host.UserManager.CheckPasswordAsync(user, "Recovered!Pass1234"));
    }

    [Fact]
    public async Task ResetPasswordDev_KeySequencePrompt_SupportsEscapeAndCtrlCCancellationAndAltGrCharacters()
    {
        var escKeys = new Queue<ConsoleKeyInfo>();
        EnqueueText(escKeys, "Partial");
        escKeys.Enqueue(new ConsoleKeyInfo('\x1b', ConsoleKey.Escape, false, false, false));
        var escPrompter = new DevBootstrapCli.KeySequenceSecretPrompter(escKeys.Dequeue);
        Assert.Null(await escPrompter.PromptAsync("New password: ", new StringWriter(), CancellationToken.None));

        var ctrlCKeys = new Queue<ConsoleKeyInfo>();
        EnqueueText(ctrlCKeys, "Partial");
        ctrlCKeys.Enqueue(new ConsoleKeyInfo('\x03', ConsoleKey.C, false, alt: false, control: true));
        var ctrlCPrompter = new DevBootstrapCli.KeySequenceSecretPrompter(ctrlCKeys.Dequeue);
        Assert.Null(await ctrlCPrompter.PromptAsync("New password: ", new StringWriter(), CancellationToken.None));

        // AltGr+C (Control + Alt together) should append the character rather than cancelling.
        var altGrKeys = new Queue<ConsoleKeyInfo>();
        altGrKeys.Enqueue(new ConsoleKeyInfo('@', ConsoleKey.C, false, alt: true, control: true));
        altGrKeys.Enqueue(new ConsoleKeyInfo('\r', ConsoleKey.Enter, false, false, false));
        var altGrPrompter = new DevBootstrapCli.KeySequenceSecretPrompter(altGrKeys.Dequeue);
        Assert.Equal("@", await altGrPrompter.PromptAsync("New password: ", new StringWriter(), CancellationToken.None));
    }

    private static void EnqueueText(Queue<ConsoleKeyInfo> queue, string text)
    {
        foreach (var ch in text)
        {
            var shift = char.IsUpper(ch);
            queue.Enqueue(new ConsoleKeyInfo(ch, 0, shift, false, false));
        }
    }

    private static AuthController CreateAuthController(UserManager<ApplicationUser> userManager, string environmentName)
    {
        var controller = new AuthController(
            userManager,
            NullLogger<AuthController>.Instance,
            new StubCredentialValidator(),
            new StubAccessTokenIssuer(),
            new StubRefreshTokenService(),
            new StubAntiforgery(),
            new AllowedOriginValidator(Options.Create(new AllowedOriginsOptions { Origins = ["http://localhost:4200"] })),
            Options.Create(new RefreshTokenCookieOptions()),
            new StubWebHostEnvironment(environmentName));

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext(),
        };
        return controller;
    }

    private sealed class BootstrapTestHost : IDisposable
    {
        private readonly ServiceProvider provider;
        private readonly RecordingLoggerProvider loggerProvider;

        private BootstrapTestHost(
            ServiceProvider provider,
            InMemoryBootstrapUserStore userStore,
            InMemoryBootstrapRoleStore roleStore,
            InMemoryBootstrapRefreshTokenService refreshTokens,
            RecordingLoggerProvider loggerProvider)
        {
            this.provider = provider;
            this.loggerProvider = loggerProvider;
            Store = userStore;
            RefreshTokens = refreshTokens;
            userStore.AttachRoleStore(roleStore);
            UserManager = provider.GetRequiredService<UserManager<ApplicationUser>>();
            IdentityOptions = provider.GetRequiredService<IOptions<IdentityOptions>>().Value;
        }

        public IServiceProvider Services => provider;
        public InMemoryBootstrapUserStore Store { get; }
        public InMemoryBootstrapRefreshTokenService RefreshTokens { get; }
        public UserManager<ApplicationUser> UserManager { get; }
        public IdentityOptions IdentityOptions { get; }
        public IReadOnlyList<string> Logs => loggerProvider.Messages;

        public ApplicationUser SeedUser(string email, bool emailConfirmed, params string[] roles)
        {
            var user = new ApplicationUser
            {
                Id = Guid.NewGuid().ToString("N"),
                UserName = email,
                Email = email,
                FullName = "Test User",
                EmailConfirmed = emailConfirmed,
                SecurityStamp = Guid.NewGuid().ToString("N"),
            };
            Store.SeedUser(user, roles);
            return user;
        }

        public ApplicationUser SeedUserWithPassword(
            string email,
            bool emailConfirmed,
            string initialPassword,
            params string[] roles)
        {
            var user = SeedUser(email, emailConfirmed, roles);
            user.PasswordHash = new PasswordHasher<ApplicationUser>().HashPassword(user, initialPassword);
            return user;
        }

        public static BootstrapTestHost Create()
        {
            var userStore = new InMemoryBootstrapUserStore();
            var roleStore = new InMemoryBootstrapRoleStore();
            var refreshTokens = new InMemoryBootstrapRefreshTokenService();
            var loggerProvider = new RecordingLoggerProvider();
            roleStore.SeedRole(ApplicationRoles.User);
            roleStore.SeedRole(ApplicationRoles.Admin);

            var services = new ServiceCollection();
            services.AddLogging(logging =>
            {
                logging.ClearProviders();
                logging.AddProvider(loggerProvider);
            });
            services.AddDataProtection();
            services.AddHttpContextAccessor();
            services.AddAuthentication();
            services.AddApplicationIdentity();
            services.Configure<AllowedOriginsOptions>(options =>
            {
                options.Origins = ["http://localhost:4200"];
            });
            services.AddSingleton<IUserStore<ApplicationUser>>(userStore);
            services.AddSingleton<IRoleStore<IdentityRole>>(roleStore);
            services.AddSingleton<IRefreshTokenService>(refreshTokens);

            return new BootstrapTestHost(services.BuildServiceProvider(), userStore, roleStore, refreshTokens, loggerProvider);
        }

        public void Dispose() => provider.Dispose();
    }

    private sealed class InMemoryBootstrapUserStore :
        IUserStore<ApplicationUser>,
        IUserEmailStore<ApplicationUser>,
        IUserPasswordStore<ApplicationUser>,
        IUserRoleStore<ApplicationUser>,
        IUserSecurityStampStore<ApplicationUser>
    {
        private readonly List<ApplicationUser> users = [];
        private readonly Dictionary<string, HashSet<string>> userRoles = new(StringComparer.Ordinal);
        private InMemoryBootstrapRoleStore? roleStore;

        public int AddToRoleCallCount { get; private set; }
        public bool ConfirmedViaIdentityToken { get; private set; }

        public void AttachRoleStore(InMemoryBootstrapRoleStore roles) => roleStore = roles;

        public void SeedUser(ApplicationUser user, params string[] assignedRoles)
        {
            user.NormalizedUserName = user.UserName?.ToUpperInvariant();
            user.NormalizedEmail = user.Email?.ToUpperInvariant();
            users.Add(user);
            userRoles[user.Id] = new HashSet<string>(assignedRoles.Select(r => r.ToUpperInvariant()), StringComparer.Ordinal);
        }

        public Task<IdentityResult> CreateAsync(ApplicationUser user, CancellationToken cancellationToken)
        {
            users.Add(user);
            userRoles[user.Id] = new HashSet<string>(StringComparer.Ordinal);
            return Task.FromResult(IdentityResult.Success);
        }

        public Task<IdentityResult> UpdateAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            Task.FromResult(IdentityResult.Success);

        public Task<IdentityResult> DeleteAsync(ApplicationUser user, CancellationToken cancellationToken)
        {
            users.Remove(user);
            userRoles.Remove(user.Id);
            return Task.FromResult(IdentityResult.Success);
        }

        public Task<ApplicationUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) =>
            Task.FromResult(users.SingleOrDefault(u => u.Id == userId));

        public Task<ApplicationUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) =>
            Task.FromResult(users.SingleOrDefault(u => u.NormalizedUserName == normalizedUserName));

        public Task<string?> GetNormalizedUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            Task.FromResult(user.NormalizedUserName);

        public Task SetNormalizedUserNameAsync(ApplicationUser user, string? normalizedName, CancellationToken cancellationToken)
        {
            user.NormalizedUserName = normalizedName;
            return Task.CompletedTask;
        }

        public Task<string> GetUserIdAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            Task.FromResult(user.Id);

        public Task<string?> GetUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            Task.FromResult(user.UserName);

        public Task SetUserNameAsync(ApplicationUser user, string? userName, CancellationToken cancellationToken)
        {
            user.UserName = userName;
            return Task.CompletedTask;
        }

        public Task SetEmailAsync(ApplicationUser user, string? email, CancellationToken cancellationToken)
        {
            user.Email = email;
            return Task.CompletedTask;
        }

        public Task<string?> GetEmailAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            Task.FromResult(user.Email);

        public Task<bool> GetEmailConfirmedAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            Task.FromResult(user.EmailConfirmed);

        public Task SetEmailConfirmedAsync(ApplicationUser user, bool confirmed, CancellationToken cancellationToken)
        {
            user.EmailConfirmed = confirmed;
            if (confirmed)
            {
                ConfirmedViaIdentityToken = true;
            }
            return Task.CompletedTask;
        }

        public Task<ApplicationUser?> FindByEmailAsync(string normalizedEmail, CancellationToken cancellationToken) =>
            Task.FromResult(users.SingleOrDefault(u => u.NormalizedEmail == normalizedEmail));

        public Task<string?> GetNormalizedEmailAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            Task.FromResult(user.NormalizedEmail);

        public Task SetNormalizedEmailAsync(ApplicationUser user, string? normalizedEmail, CancellationToken cancellationToken)
        {
            user.NormalizedEmail = normalizedEmail;
            return Task.CompletedTask;
        }

        public Task AddToRoleAsync(ApplicationUser user, string roleName, CancellationToken cancellationToken)
        {
            AddToRoleCallCount++;
            userRoles[user.Id].Add(roleName.ToUpperInvariant());
            return Task.CompletedTask;
        }

        public Task RemoveFromRoleAsync(ApplicationUser user, string roleName, CancellationToken cancellationToken)
        {
            userRoles[user.Id].Remove(roleName.ToUpperInvariant());
            return Task.CompletedTask;
        }

        public Task<IList<string>> GetRolesAsync(ApplicationUser user, CancellationToken cancellationToken)
        {
            IList<string> assigned = (roleStore?.Roles ?? [])
                .Where(role => userRoles[user.Id].Contains(role.NormalizedName!))
                .Select(role => role.Name!)
                .ToList();
            return Task.FromResult(assigned);
        }

        public Task<bool> IsInRoleAsync(ApplicationUser user, string roleName, CancellationToken cancellationToken) =>
            Task.FromResult(userRoles.TryGetValue(user.Id, out var set) && set.Contains(roleName.ToUpperInvariant()));

        public Task<IList<ApplicationUser>> GetUsersInRoleAsync(string roleName, CancellationToken cancellationToken)
        {
            var normalized = roleName.ToUpperInvariant();
            IList<ApplicationUser> matches = users
                .Where(u => userRoles.TryGetValue(u.Id, out var set) && set.Contains(normalized))
                .ToList();
            return Task.FromResult(matches);
        }

        public Task SetSecurityStampAsync(ApplicationUser user, string stamp, CancellationToken cancellationToken)
        {
            user.SecurityStamp = stamp;
            return Task.CompletedTask;
        }

        public Task<string?> GetSecurityStampAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            Task.FromResult(user.SecurityStamp);

        public Task SetPasswordHashAsync(ApplicationUser user, string? passwordHash, CancellationToken cancellationToken)
        {
            user.PasswordHash = passwordHash;
            return Task.CompletedTask;
        }

        public Task<string?> GetPasswordHashAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            Task.FromResult(user.PasswordHash);

        public Task<bool> HasPasswordAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            Task.FromResult(user.PasswordHash is not null);

        public void Dispose() { }
    }

    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public List<string> Messages { get; } = [];

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(Messages);

        public void Dispose() { }

        private sealed class RecordingLogger(List<string> messages) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                messages.Add(formatter(state, exception));
            }
        }
    }

    private sealed class InMemoryBootstrapRoleStore : IRoleStore<IdentityRole>
    {
        private readonly List<IdentityRole> roles = [];

        public IReadOnlyList<IdentityRole> Roles => roles;

        public void SeedRole(string roleName)
        {
            roles.Add(new IdentityRole
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = roleName,
                NormalizedName = roleName.ToUpperInvariant(),
            });
        }

        public Task<IdentityResult> CreateAsync(IdentityRole role, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityResult> UpdateAsync(IdentityRole role, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityResult> DeleteAsync(IdentityRole role, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityRole?> FindByIdAsync(string roleId, CancellationToken cancellationToken) =>
            Task.FromResult(roles.SingleOrDefault(r => r.Id == roleId));

        public Task<IdentityRole?> FindByNameAsync(string normalizedRoleName, CancellationToken cancellationToken) =>
            Task.FromResult(roles.SingleOrDefault(r => r.NormalizedName == normalizedRoleName));

        public Task<string> GetRoleIdAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(role.Id);

        public Task<string?> GetRoleNameAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(role.Name);

        public Task SetRoleNameAsync(IdentityRole role, string? roleName, CancellationToken cancellationToken)
        {
            role.Name = roleName;
            return Task.CompletedTask;
        }

        public Task<string?> GetNormalizedRoleNameAsync(IdentityRole role, CancellationToken cancellationToken) =>
            Task.FromResult(role.NormalizedName);

        public Task SetNormalizedRoleNameAsync(IdentityRole role, string? normalizedName, CancellationToken cancellationToken)
        {
            role.NormalizedName = normalizedName;
            return Task.CompletedTask;
        }

        public void Dispose() { }
    }

    private sealed class StubCredentialValidator : ILoginCredentialValidationService
    {
        public Task<LoginCredentialValidationResult> ValidateAsync(string? email, string? password) =>
            Task.FromResult(LoginCredentialValidationResult.InvalidCredentials);
    }

    private sealed class StubAccessTokenIssuer : IAccessTokenIssuer
    {
        public Task<IssuedAccessToken> IssueAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IssuedAccessToken> IssueAsync(ApplicationUser user, IReadOnlyList<string> roles, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StubRefreshTokenService : IRefreshTokenService
    {
        public Task<RefreshTokenOperationResult> CreateFamilyAsync(string userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<RefreshTokenOperationResult> RotateAsync(string? presentedToken, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task LogoutAsync(string? rawToken, CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task<bool> RevokeFamilyAsync(string userId, Guid familyId, string reason, CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<int> RevokeAllForUserAsync(string userId, string reason, CancellationToken cancellationToken = default) =>
            Task.FromResult(0);
    }

    private sealed class InMemoryBootstrapRefreshTokenService : IRefreshTokenService
    {
        private readonly Dictionary<Guid, (string UserId, bool Active)> families = [];

        public int RevokeAllCalls { get; private set; }
        public string? LastRevokedUserId { get; private set; }
        public string? LastRevocationReason { get; private set; }

        public bool IsFamilyActive(Guid familyId) =>
            families.TryGetValue(familyId, out var entry) && entry.Active;

        public Task<RefreshTokenOperationResult> CreateFamilyAsync(string userId, CancellationToken cancellationToken = default)
        {
            var familyId = Guid.NewGuid();
            families[familyId] = (userId, true);
            return Task.FromResult(RefreshTokenOperationResult.Success(
                $"raw-{familyId:N}",
                familyId,
                DateTimeOffset.UtcNow.AddDays(30),
                userId));
        }

        public Task<RefreshTokenOperationResult> RotateAsync(string? presentedToken, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task LogoutAsync(string? presentedToken, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<bool> RevokeFamilyAsync(string userId, Guid familyId, string reason, CancellationToken cancellationToken = default)
        {
            if (families.TryGetValue(familyId, out var entry) && entry.UserId == userId && entry.Active)
            {
                families[familyId] = (userId, false);
                return Task.FromResult(true);
            }

            return Task.FromResult(false);
        }

        public Task<int> RevokeAllForUserAsync(string userId, string reason, CancellationToken cancellationToken = default)
        {
            RevokeAllCalls++;
            LastRevokedUserId = userId;
            LastRevocationReason = reason;

            var targetIds = families
                .Where(pair => pair.Value.UserId == userId && pair.Value.Active)
                .Select(pair => pair.Key)
                .ToArray();
            foreach (var familyId in targetIds)
            {
                families[familyId] = (userId, false);
            }

            return Task.FromResult(targetIds.Length);
        }
    }

    private sealed class StubAntiforgery : IAntiforgery
    {
        public AntiforgeryTokenSet GetAndStoreTokens(HttpContext httpContext) => throw new NotSupportedException();
        public AntiforgeryTokenSet GetTokens(HttpContext httpContext) => throw new NotSupportedException();
        public Task<bool> IsRequestValidAsync(HttpContext httpContext) => Task.FromResult(true);
        public Task ValidateRequestAsync(HttpContext httpContext) => Task.CompletedTask;
        public void SetCookieTokenAndHeader(HttpContext httpContext) { }
    }

    private sealed class StubWebHostEnvironment(string environmentName) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "AICompass.Api";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
