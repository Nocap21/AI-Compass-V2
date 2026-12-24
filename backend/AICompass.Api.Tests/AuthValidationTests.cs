using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Contracts;
using AICompass.Api.Controllers;
using AICompass.Api.Configuration;
using AICompass.Api.Models;
using AICompass.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class AuthValidationTests
{
    private const string ValidPassword = "Valid!Password123";

    [Fact]
    public void RegisterRequest_RejectsMissingNameInvalidEmailAndMissingPassword()
    {
        var request = new RegisterRequest
        {
            FullName = " ",
            Email = "not-an-email",
            Password = "",
        };

        var errors = new List<ValidationResult>();
        var isValid = Validator.TryValidateObject(request, new ValidationContext(request), errors, true);

        Assert.False(isValid);
        Assert.Contains(errors, error => error.MemberNames.Contains(nameof(RegisterRequest.FullName)));
        Assert.Contains(errors, error => error.MemberNames.Contains(nameof(RegisterRequest.Email)));
        Assert.Contains(errors, error => error.MemberNames.Contains(nameof(RegisterRequest.Password)));
    }

    [Fact]
    public void RegisterRequest_RejectsOverLimitPasswordAndAcceptsMaximumLengthPassword()
    {
        var tooLong = new RegisterRequest
        {
            FullName = "Ada Lovelace",
            Email = "ada@example.com",
            Password = new string('x', 1025),
        };
        var tooLongErrors = new List<ValidationResult>();
        Assert.False(Validator.TryValidateObject(tooLong, new ValidationContext(tooLong), tooLongErrors, validateAllProperties: true));
        Assert.Contains(tooLongErrors, error => error.MemberNames.Contains(nameof(RegisterRequest.Password)));

        var atLimit = new RegisterRequest
        {
            FullName = "Ada Lovelace",
            Email = "ada@example.com",
            Password = new string('x', 1024),
        };
        var atLimitErrors = new List<ValidationResult>();
        Assert.True(Validator.TryValidateObject(atLimit, new ValidationContext(atLimit), atLimitErrors, validateAllProperties: true));
        Assert.Empty(atLimitErrors);
    }

    [Fact]
    public async Task ApplicationUserValidator_RejectsInvalidFullNameAndTrimsValidName()
    {
        var validator = new ApplicationUserValidator();
        var invalidResult = await validator.ValidateAsync(null!, new ApplicationUser { FullName = "  " });
        var validUser = new ApplicationUser { FullName = "  Ada Lovelace  " };
        var validResult = await validator.ValidateAsync(null!, validUser);

        Assert.False(invalidResult.Succeeded);
        Assert.True(validResult.Succeeded);
        Assert.Equal("Ada Lovelace", validUser.FullName);
    }

    [Fact]
    public async Task Register_ReturnsGenericAcceptedResponseForDuplicateEmail()
    {
        var controller = CreateController(new FakeUserManager(), new FakeRegistrationService(
            new RegistrationResult(RegistrationStatus.Accepted)));

        var action = await controller.Register(ValidRegistration(), CancellationToken.None);

        var accepted = Assert.IsType<AcceptedResult>(action.Result);
        Assert.Equal(StatusCodes.Status202Accepted, accepted.StatusCode);
        Assert.Equal("If the address can receive email, confirmation instructions will be sent.",
            Assert.IsType<RegistrationAcceptedResponse>(accepted.Value).Message);
    }

    [Fact]
    public async Task Register_ReturnsGenericResponseWithoutSession()
    {
        var userManager = new FakeUserManager();
        var registrationService = new FakeRegistrationService(new RegistrationResult(RegistrationStatus.Accepted));
        var controller = CreateController(userManager, registrationService);
        var request = ValidRegistration();

        var action = await controller.Register(request, CancellationToken.None);

        var accepted = Assert.IsType<AcceptedResult>(action.Result);
        Assert.Equal(StatusCodes.Status202Accepted, accepted.StatusCode);
        Assert.Equal(request, registrationService.RequestPassed);
        Assert.DoesNotContain("Set-Cookie", controller.Response.Headers.Keys);
        Assert.DoesNotContain("PasswordHash", typeof(RegistrationAcceptedResponse).GetProperties().Select(property => property.Name));
        Assert.DoesNotContain("SecurityStamp", typeof(RegistrationAcceptedResponse).GetProperties().Select(property => property.Name));
    }

    [Fact]
    public async Task RegisterRequest_IgnoresUnknownClientRoleField()
    {
        var request = JsonSerializer.Deserialize<RegisterRequest>(
            "{\"FullName\":\"Ada Lovelace\",\"Email\":\"ada@example.com\",\"Password\":\"Valid!Password123\",\"Role\":\"Admin\"}")!;
        var userManager = new FakeUserManager();
        var registrationService = new FakeRegistrationService(new RegistrationResult(RegistrationStatus.Accepted));
        var controller = CreateController(userManager, registrationService);

        var action = await controller.Register(request, CancellationToken.None);

        Assert.Equal(StatusCodes.Status202Accepted, Assert.IsType<AcceptedResult>(action.Result).StatusCode);
        Assert.NotNull(registrationService.RequestPassed);
        Assert.DoesNotContain(typeof(RegisterRequest).GetProperties(), property => property.Name == "Role");
    }

    [Fact]
    public async Task Register_ReturnsUnavailableWhenRegistrationCannotProceed()
    {
        var userManager = new FakeUserManager();
        var controller = CreateController(userManager, new FakeRegistrationService(new RegistrationResult(RegistrationStatus.Unavailable)));

        var action = await controller.Register(ValidRegistration(), CancellationToken.None);

        var failure = Assert.IsType<ObjectResult>(action.Result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, failure.StatusCode);
    }

    [Fact]
    public async Task ResendConfirmation_ReturnsGenericAcceptedResponse()
    {
        var resendService = new FakeResendService(new RegistrationResult(RegistrationStatus.Accepted));
        var controller = CreateController(new FakeUserManager(), resendService: resendService);
        var request = new ResendConfirmationRequest { Email = "ada@example.com" };

        var action = await controller.ResendConfirmation(request, CancellationToken.None);

        var accepted = Assert.IsType<AcceptedResult>(action.Result);
        Assert.Equal(StatusCodes.Status202Accepted, accepted.StatusCode);
        Assert.Equal("If the address can receive email, confirmation instructions will be sent.",
            Assert.IsType<RegistrationAcceptedResponse>(accepted.Value).Message);
        Assert.Equal(request, resendService.RequestPassed);
    }

    [Fact]
    public async Task ResendConfirmation_ReturnsUnavailableWhenServiceCannotProceed()
    {
        var resendService = new FakeResendService(new RegistrationResult(RegistrationStatus.Unavailable));
        var controller = CreateController(new FakeUserManager(), resendService: resendService);

        var action = await controller.ResendConfirmation(new ResendConfirmationRequest { Email = "ada@example.com" }, CancellationToken.None);

        var failure = Assert.IsType<ObjectResult>(action.Result);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, failure.StatusCode);
    }

    [Fact]
    public void ResendConfirmation_HasCorsAndRateLimitingAttributes()
    {
        var method = typeof(AuthController).GetMethod(nameof(AuthController.ResendConfirmation))!;
        var cors = method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Cors.EnableCorsAttribute), inherit: true)
            .Cast<Microsoft.AspNetCore.Cors.EnableCorsAttribute>()
            .SingleOrDefault();
        var rateLimit = method.GetCustomAttributes(typeof(Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute), inherit: true)
            .Cast<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()
            .SingleOrDefault();

        Assert.NotNull(cors);
        Assert.Equal(AICompass.Api.Configuration.AllowedOriginsOptions.CorsPolicyName, cors.PolicyName);
        Assert.NotNull(rateLimit);
        Assert.Equal("ResendConfirmationAttempts", rateLimit.PolicyName);
    }

    [Fact]
    public void Login_HasCorsAndRateLimitingAttributes()
    {
        var method = typeof(AuthController).GetMethod(nameof(AuthController.Login))!;
        var cors = method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Cors.EnableCorsAttribute), inherit: true)
            .Cast<Microsoft.AspNetCore.Cors.EnableCorsAttribute>()
            .SingleOrDefault();
        var rateLimit = method.GetCustomAttributes(typeof(Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute), inherit: true)
            .Cast<Microsoft.AspNetCore.RateLimiting.EnableRateLimitingAttribute>()
            .SingleOrDefault();

        Assert.NotNull(cors);
        Assert.Equal(AICompass.Api.Configuration.AllowedOriginsOptions.CorsPolicyName, cors.PolicyName);
        Assert.NotNull(rateLimit);
        Assert.Equal("LoginAttempts", rateLimit.PolicyName);
    }

    private static AuthController CreateController(
        FakeUserManager userManager,
        FakeRegistrationService? registrationService = null,
        FakeResendService? resendService = null) =>
        new AuthController(
            userManager,
            NullLogger<AuthController>.Instance,
            null!,
            null!,
            null!,
            null!,
            null!,
            Options.Create(new RefreshTokenCookieOptions()),
            null!,
            registrationService ?? new FakeRegistrationService(new RegistrationResult(RegistrationStatus.Accepted)),
            resendService ?? new FakeResendService(new RegistrationResult(RegistrationStatus.Accepted)))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };

    private sealed class FakeResendService(RegistrationResult result) : IEmailConfirmationResendService
    {
        public ResendConfirmationRequest? RequestPassed { get; private set; }

        public Task<RegistrationResult> ResendAsync(ResendConfirmationRequest request, CancellationToken cancellationToken)
        {
            RequestPassed = request;
            return Task.FromResult(result);
        }
    }

    private sealed class FakeRegistrationService(RegistrationResult result) : IRegistrationService
    {
        public RegisterRequest? RequestPassed { get; private set; }

        public Task<RegistrationResult> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
        {
            RequestPassed = request;
            return Task.FromResult(result);
        }
    }

    private static RegisterRequest ValidRegistration() => new()
    {
        FullName = "  Ada Lovelace  ",
        Email = "ada@example.com",
        Password = ValidPassword,
    };

    private sealed class FakeUserManager : UserManager<ApplicationUser>
    {
        public FakeUserManager()
            : base(
                new UnusedUserStore(),
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                new PasswordHasher<ApplicationUser>(),
                Array.Empty<IUserValidator<ApplicationUser>>(),
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                new ServiceCollection().BuildServiceProvider(),
                NullLogger<UserManager<ApplicationUser>>.Instance)
        {
        }

        public IdentityResult CreateResult { get; init; } = IdentityResult.Success;

        public ApplicationUser? CreatedUser { get; private set; }

        public string? PasswordPassedToCreate { get; private set; }

        public IdentityResult AddToRoleResult { get; init; } = IdentityResult.Success;

        public IdentityResult DeleteResult { get; init; } = IdentityResult.Success;

        public bool RoleWasAssigned { get; private set; }

        public bool DeleteAttempted { get; private set; }

        public bool UserWasDeleted { get; private set; }

        public string? RolePassedToAdd { get; private set; }

        public override Task<IdentityResult> CreateAsync(ApplicationUser user, string password)
        {
            CreatedUser = user;
            PasswordPassedToCreate = password;
            return Task.FromResult(CreateResult);
        }

        public override Task<IdentityResult> DeleteAsync(ApplicationUser user)
        {
            DeleteAttempted = true;
            UserWasDeleted = DeleteResult.Succeeded;
            return Task.FromResult(DeleteResult);
        }

        public override Task<IdentityResult> AddToRoleAsync(ApplicationUser user, string roleName)
        {
            RoleWasAssigned = true;
            RolePassedToAdd = roleName;
            return Task.FromResult(AddToRoleResult);
        }

    }

    private sealed class FakeRoleManager : RoleManager<IdentityRole>
    {
        private readonly bool roleExists;

        public FakeRoleManager(bool roleExists)
            : base(
                new UnusedRoleStore(),
                Array.Empty<IRoleValidator<IdentityRole>>(),
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                NullLogger<RoleManager<IdentityRole>>.Instance)
        {
            this.roleExists = roleExists;
        }

        public override Task<bool> RoleExistsAsync(string roleName) => Task.FromResult(roleExists);
    }

    private sealed class UnusedRoleStore : IRoleStore<IdentityRole>
    {
        public Task<IdentityResult> CreateAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> UpdateAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> DeleteAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityRole?> FindByIdAsync(string roleId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityRole?> FindByNameAsync(string normalizedRoleName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string> GetRoleIdAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetRoleNameAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetRoleNameAsync(IdentityRole role, string? roleName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetNormalizedRoleNameAsync(IdentityRole role, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetNormalizedRoleNameAsync(IdentityRole role, string? normalizedName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public void Dispose() { }
    }

    private sealed class UnusedUserStore : IUserStore<ApplicationUser>
    {
        public Task<IdentityResult> CreateAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityResult> UpdateAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IdentityResult> DeleteAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ApplicationUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ApplicationUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> GetNormalizedUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string> GetUserIdAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> GetUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SetNormalizedUserNameAsync(ApplicationUser user, string? normalizedName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task SetUserNameAsync(ApplicationUser user, string? userName, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public void Dispose()
        {
        }
    }
}
