using System.ComponentModel.DataAnnotations;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using AICompass.Api.Authentication;
using AICompass.Api.Authorization;
using AICompass.Api.Configuration;
using AICompass.Api.Contracts;
using AICompass.Api.Controllers;
using AICompass.Api.Models;
using AICompass.Api.Services;
using AICompass.Api.Services.RefreshTokens;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class AuthLoginTests
{
    private static readonly DateTimeOffset Now = new(2026, 4, 7, 11, 30, 0, TimeSpan.Zero);
    private const string RawRefreshToken = "test-only-refresh-token-never-return-in-response";
    private const string TrustedOrigin = "https://client.example.test";
    private const string CsrfRequestToken = "test-only-csrf-request-token";

    [Fact]
    public async Task Login_SucceedsWithJwtClaimsSafeUserAndRefreshCookieFromServiceExpiry()
    {
        var user = CreateUser();
        var userManager = new TestUserManager(["User"]);
        var refreshService = new FakeRefreshTokenService(RefreshTokenOperationResult.Success(
            RawRefreshToken,
            Guid.NewGuid(),
            Now.AddDays(30)));
        var jwtOptions = CreateJwtOptions();
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.Authenticated(user)),
            userManager,
            new AccessTokenIssuer(userManager, Options.Create(jwtOptions), new FixedTimeProvider(Now)),
            refreshService,
            environmentName: "Production",
            storedUser: user);

        var action = await controller.Login(ValidRequest(), CancellationToken.None);

        var response = Assert.IsType<LoginResponse>(Assert.IsType<OkObjectResult>(action.Result).Value);
        Assert.Equal(1, refreshService.CreateFamilyCalls);
        Assert.Equal(user.Id, refreshService.CreatedForUserId);
        Assert.Equal(900, response.ExpiresIn);
        Assert.Equal(user.Id, response.User.Id);
        Assert.Equal(user.FullName, response.User.FullName);
        Assert.Equal(user.Email, response.User.Email);
        Assert.Equal(["User"], response.User.Roles);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(response.AccessToken);
        Assert.Equal(jwtOptions.Issuer, jwt.Issuer);
        Assert.Equal([jwtOptions.Audience], jwt.Audiences);
        Assert.Equal(user.Id, jwt.Claims.Single(claim => claim.Type == JwtRegisteredClaimNames.Sub).Value);
        Assert.Equal(user.Email, jwt.Claims.Single(claim => claim.Type == JwtRegisteredClaimNames.Email).Value);
        Assert.Contains(jwt.Claims, claim => claim.Type == JwtClaimTypes.Role && claim.Value == "User");
        Assert.Equal(Now.AddMinutes(15).ToUnixTimeSeconds(), new DateTimeOffset(jwt.ValidTo, TimeSpan.Zero).ToUnixTimeSeconds());

        var cookie = Assert.Single(controller.Response.Headers["Set-Cookie"]);
        Assert.Contains($"{RawRefreshToken}", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(Now.AddDays(30).ToString("R", System.Globalization.CultureInfo.InvariantCulture), cookie, StringComparison.OrdinalIgnoreCase);

        var body = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain(RawRefreshToken, body);
        Assert.DoesNotContain(RawRefreshToken, string.Join("\n", controller.Response.Headers
            .Where(header => !string.Equals(header.Key, "Set-Cookie", StringComparison.OrdinalIgnoreCase))
            .SelectMany(header => header.Value.ToArray())));
    }

    [Fact]
    public async Task Login_UnknownIncorrectAndLockedCredentialsHaveIdenticalGenericFailuresAndCreateNoFamily()
    {
        var invalidCases = new[]
        {
            LoginCredentialValidationResult.InvalidCredentials,
            LoginCredentialValidationResult.InvalidCredentials,
            LoginCredentialValidationResult.InvalidCredentials,
        };
        var responses = new List<ProblemDetails>();

        foreach (var invalidCase in invalidCases)
        {
            var refreshService = new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid());
            var controller = CreateController(
                new FakeCredentialValidator(invalidCase),
                new TestUserManager([]),
                new FakeAccessTokenIssuer(),
                refreshService);

            var action = await controller.Login(ValidRequest(), CancellationToken.None);

            var unauthorized = Assert.IsType<UnauthorizedObjectResult>(action.Result);
            var problem = Assert.IsType<ProblemDetails>(unauthorized.Value);
            Assert.Equal(StatusCodes.Status401Unauthorized, problem.Status);
            responses.Add(problem);
            Assert.Equal(0, refreshService.CreateFamilyCalls);
            Assert.Equal(0, controller.Response.Headers["Set-Cookie"].Count);
        }

        Assert.All(responses, response =>
        {
            Assert.Equal(responses[0].Title, response.Title);
            Assert.Equal(responses[0].Detail, response.Detail);
            Assert.Equal(responses[0].Status, response.Status);
        });
    }

    [Fact]
    public async Task Login_FamilyCreationFailureReturnsNoSuccessOrCookie()
    {
        var refreshService = new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid());
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.Authenticated(CreateUser())),
            new TestUserManager([]),
            new FakeAccessTokenIssuer(),
            refreshService);

        var action = await controller.Login(ValidRequest(), CancellationToken.None);

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, Assert.IsType<ObjectResult>(action.Result).StatusCode);
        Assert.Equal(0, controller.Response.Headers["Set-Cookie"].Count);
    }

    [Fact]
    public async Task Login_AccessTokenFailureRevokesNewFamilyAndDoesNotSetCookie()
    {
        var refreshService = new FakeRefreshTokenService(RefreshTokenOperationResult.Success(
            RawRefreshToken,
            Guid.NewGuid(),
            Now.AddDays(30)));
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.Authenticated(CreateUser())),
            new TestUserManager([]),
            new FakeAccessTokenIssuer { Failure = new InvalidOperationException("sensitive issuer detail") },
            refreshService);

        var action = await controller.Login(ValidRequest(), CancellationToken.None);

        Assert.Equal(StatusCodes.Status500InternalServerError, Assert.IsType<ObjectResult>(action.Result).StatusCode);
        Assert.Equal(0, controller.Response.Headers["Set-Cookie"].Count);
        Assert.Equal(1, refreshService.RevokeCalls);
        Assert.Equal("LoginAccessTokenIssuanceFailed", refreshService.RevocationReason);
    }

    [Fact]
    public async Task Login_ProductionCookieRemainsSecureEvenIfDevelopmentOverrideIsDisabled()
    {
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.Authenticated(CreateUser())),
            new TestUserManager([]),
            new FakeAccessTokenIssuer(),
            new FakeRefreshTokenService(RefreshTokenOperationResult.Success(
                RawRefreshToken,
                Guid.NewGuid(),
                Now.AddDays(30))),
            environmentName: "Production",
            secureInDevelopment: false);

        await controller.Login(ValidRequest(), CancellationToken.None);

        var cookie = Assert.Single(controller.Response.Headers["Set-Cookie"]);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LoginRequest_RequiresValidEmailAndReasonableFieldLengths()
    {
        var request = new LoginRequest { Email = "bad", Password = new string('x', 1025) };
        var errors = new List<ValidationResult>();

        Assert.False(Validator.TryValidateObject(request, new ValidationContext(request), errors, validateAllProperties: true));
        Assert.Contains(errors, error => error.MemberNames.Contains(nameof(LoginRequest.Email)));
        Assert.Contains(errors, error => error.MemberNames.Contains(nameof(LoginRequest.Password)));
    }

    [Fact]
    public void CsrfEndpointIssuesOnlyTheRequestTokenWithoutValidatingAnExistingToken()
    {
        var antiforgery = new FakeAntiforgery(isValid: false);
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager([]),
            new FakeAccessTokenIssuer(),
            new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid()),
            antiforgery: antiforgery);

        var action = controller.GetCsrfToken();

        var response = Assert.IsType<CsrfTokenResponse>(Assert.IsType<OkObjectResult>(action.Result).Value);
        Assert.Equal(CsrfRequestToken, response.RequestToken);
        Assert.Equal(0, antiforgery.ValidateCalls);
        Assert.DoesNotContain("cookie-token", JsonSerializer.Serialize(response));
        Assert.Equal("no-store", controller.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task Refresh_UsesCookieRotatesOnceAndIssuesJwtFromCurrentIdentityRoles()
    {
        var user = CreateUser();
        var familyId = Guid.NewGuid();
        var successorRawToken = "successor-refresh-token-only-in-cookie";
        var expiresAt = Now.AddDays(17);
        var refreshService = new FakeRefreshTokenService(
            RefreshTokenOperationResult.Invalid(),
            RefreshTokenOperationResult.Success(successorRawToken, familyId, expiresAt, user.Id));
        var userManager = new TestUserManager(["Admin", "User"], user);
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            userManager,
            new AccessTokenIssuer(userManager, Options.Create(CreateJwtOptions()), new FixedTimeProvider(Now)),
            refreshService,
            requestCookie: "presented-refresh-token");

        var action = await controller.Refresh(CancellationToken.None);

        var response = Assert.IsType<LoginResponse>(Assert.IsType<OkObjectResult>(action.Result).Value);
        Assert.Equal(1, refreshService.RotateCalls);
        Assert.Equal(1, userManager.GetRolesCalls);
        Assert.Equal("presented-refresh-token", refreshService.PresentedToken);
        Assert.Equal(0, refreshService.CreateFamilyCalls);
        Assert.Equal(["Admin", "User"], response.User.Roles);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(response.AccessToken);
        Assert.Equal(["Admin", "User"], jwt.Claims
            .Where(claim => claim.Type == JwtClaimTypes.Role)
            .Select(claim => claim.Value)
            .Order(StringComparer.Ordinal));

        var cookie = Assert.Single(controller.Response.Headers["Set-Cookie"]);
        Assert.Contains(successorRawToken, cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(expiresAt.ToString("R", System.Globalization.CultureInfo.InvariantCulture), cookie, StringComparison.OrdinalIgnoreCase);
        var body = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain(successorRawToken, body);
        Assert.DoesNotContain("presented-refresh-token", body);
        Assert.DoesNotContain(successorRawToken, string.Join("\n", controller.Response.Headers
            .Where(header => !string.Equals(header.Key, "Set-Cookie", StringComparison.OrdinalIgnoreCase))
            .SelectMany(header => header.Value.ToArray())));
    }

    [Fact]
    public async Task Logout_RevokesPresentedSessionAndClearsCookieWithoutExposingDetails()
    {
        var refreshService = new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid());
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager([]), new FakeAccessTokenIssuer(), refreshService,
            requestCookie: RawRefreshToken);

        var result = await controller.Logout(CancellationToken.None);

        Assert.IsType<NoContentResult>(result);
        Assert.Equal(RawRefreshToken, refreshService.LogoutToken);
        Assert.Equal(1, refreshService.LogoutCalls);
        var cookie = Assert.Single(controller.Response.Headers.SetCookie);
        Assert.Contains("expires=", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(RawRefreshToken, cookie);
        Assert.IsType<NoContentResult>(result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://client.example.test.attacker.invalid")]
    [InlineData("https://client.example.test/path")]
    public async Task Logout_RejectsOriginBeforeAntiforgeryAndCookieProcessing(string? origin)
    {
        var antiforgery = new FakeAntiforgery(isValid: true);
        var service = new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid());
        var controller = CreateController(new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager([]), new FakeAccessTokenIssuer(), service, origin: origin,
            requestCookie: RawRefreshToken, antiforgery: antiforgery);

        var result = await controller.Logout(CancellationToken.None);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(result).StatusCode);
        Assert.Equal(0, antiforgery.ValidateCalls);
        Assert.Equal(0, service.LogoutCalls);
        Assert.Equal(0, controller.Response.Headers.SetCookie.Count);
    }

    [Fact]
    public async Task Logout_RejectsAntiforgeryBeforeCookieProcessingAndDoesNotClearCookie()
    {
        var antiforgery = new FakeAntiforgery(isValid: false);
        var service = new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid());
        var controller = CreateController(new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager([]), new FakeAccessTokenIssuer(), service,
            requestCookie: RawRefreshToken, antiforgery: antiforgery, includeCsrfRequestToken: false);

        var result = await controller.Logout(CancellationToken.None);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsType<ObjectResult>(result).StatusCode);
        Assert.Equal(1, antiforgery.ValidateCalls);
        Assert.Equal(0, service.LogoutCalls);
        Assert.Equal(0, controller.Response.Headers.SetCookie.Count);
    }

    [Fact]
    public async Task Logout_MissingOrInvalidCredentialIsIdempotentAndClearsCookie()
    {
        foreach (var token in new string?[] { null, "malformed", "unknown" })
        {
            var service = new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid());
            var controller = CreateController(new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
                new TestUserManager([]), new FakeAccessTokenIssuer(), service, requestCookie: token);

            Assert.IsType<NoContentResult>(await controller.Logout(CancellationToken.None));
            Assert.Equal(token, service.LogoutToken);
            Assert.Single(controller.Response.Headers.SetCookie);
        }
    }

    [Fact]
    public async Task Logout_PersistenceFailureReturnsGeneric503AndKeepsCookie()
    {
        var service = new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid())
        {
            LogoutFailure = new InvalidOperationException($"failed {RawRefreshToken}"),
        };
        var controller = CreateController(new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager([]), new FakeAccessTokenIssuer(), service, requestCookie: RawRefreshToken);

        var result = await controller.Logout(CancellationToken.None);

        var problem = Assert.IsType<ProblemDetails>(Assert.IsType<ObjectResult>(result).Value);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, problem.Status);
        Assert.DoesNotContain(RawRefreshToken, JsonSerializer.Serialize(problem));
        Assert.Equal(0, controller.Response.Headers.SetCookie.Count);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("https://client.example.test.attacker.invalid")]
    [InlineData("https://client.example.test/path")]
    public async Task Refresh_RejectsMissingMalformedOrUntrustedOriginBeforeCsrfAndTokenProcessing(string? origin)
    {
        var antiforgery = new FakeAntiforgery(isValid: true);
        var refreshService = new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid());
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager([]),
            new FakeAccessTokenIssuer(),
            refreshService,
            origin: origin,
            requestCookie: "presented-refresh-token",
            antiforgery: antiforgery);

        var action = await controller.Refresh(CancellationToken.None);

        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<ObjectResult>(action.Result).StatusCode);
        Assert.Equal(0, antiforgery.ValidateCalls);
        Assert.Equal(0, refreshService.RotateCalls);
        Assert.Equal(0, controller.Response.Headers["Set-Cookie"].Count);
    }

    [Fact]
    public async Task Refresh_RejectsInvalidAntiforgeryTokenBeforeTokenProcessingAndDoesNotClearCookie()
    {
        var antiforgery = new FakeAntiforgery(isValid: false);
        var refreshService = new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid());
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager([]),
            new FakeAccessTokenIssuer(),
            refreshService,
            requestCookie: "presented-refresh-token",
            antiforgery: antiforgery,
            includeCsrfRequestToken: false);

        var action = await controller.Refresh(CancellationToken.None);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsType<ObjectResult>(action.Result).StatusCode);
        Assert.Equal(1, antiforgery.ValidateCalls);
        Assert.Equal(0, refreshService.RotateCalls);
        Assert.Equal(0, controller.Response.Headers["Set-Cookie"].Count);
    }

    [Fact]
    public async Task Refresh_MissingCookieClearsItWithoutCallingLifecycleService()
    {
        var refreshService = new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid());
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager([]),
            new FakeAccessTokenIssuer(),
            refreshService,
            requestCookie: null);

        var action = await controller.Refresh(CancellationToken.None);

        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsType<UnauthorizedObjectResult>(action.Result).StatusCode);
        Assert.Equal(0, refreshService.RotateCalls);
        var clearCookie = Assert.Single(controller.Response.Headers["Set-Cookie"]);
        Assert.Contains("expires=", clearCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/api/auth", clearCookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", clearCookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Refresh_DoesNotAcceptTokenFromQueryOrOrdinaryHeader()
    {
        var refreshService = new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid());
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager([]),
            new FakeAccessTokenIssuer(),
            refreshService,
            requestCookie: null);
        controller.HttpContext.Request.QueryString = new QueryString("?refreshToken=query-token");
        controller.HttpContext.Request.Headers["X-Refresh-Token"] = "header-token";

        var action = await controller.Refresh(CancellationToken.None);

        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsType<UnauthorizedObjectResult>(action.Result).StatusCode);
        Assert.Equal(0, refreshService.RotateCalls);
    }

    [Theory]
    [InlineData(RefreshTokenOperationStatus.InvalidToken)]
    [InlineData(RefreshTokenOperationStatus.ReuseDetected)]
    public async Task Refresh_InvalidOrReusedTokenReturnsGenericUnauthorizedAndClearsCookie(
        RefreshTokenOperationStatus status)
    {
        var result = status == RefreshTokenOperationStatus.ReuseDetected
            ? RefreshTokenOperationResult.Reuse()
            : RefreshTokenOperationResult.Invalid();
        var refreshService = new FakeRefreshTokenService(RefreshTokenOperationResult.Invalid(), result);
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager([]),
            new FakeAccessTokenIssuer(),
            refreshService,
            requestCookie: "presented-refresh-token");

        var action = await controller.Refresh(CancellationToken.None);

        var unauthorized = Assert.IsType<UnauthorizedObjectResult>(action.Result);
        var problem = Assert.IsType<ProblemDetails>(unauthorized.Value);
        Assert.Equal("Invalid session", problem.Title);
        Assert.Equal(1, refreshService.RotateCalls);
        Assert.Single(controller.Response.Headers["Set-Cookie"]);
    }

    [Fact]
    public async Task Refresh_MissingUserAfterRotationRevokesFamilyAndClearsCookie()
    {
        var familyId = Guid.NewGuid();
        var refreshService = new FakeRefreshTokenService(
            RefreshTokenOperationResult.Invalid(),
            RefreshTokenOperationResult.Success("successor-raw", familyId, Now.AddDays(20), "deleted-user"));
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager([]),
            new FakeAccessTokenIssuer(),
            refreshService,
            requestCookie: "presented-refresh-token");

        var action = await controller.Refresh(CancellationToken.None);

        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsType<UnauthorizedObjectResult>(action.Result).StatusCode);
        Assert.Equal(1, refreshService.RevokeCalls);
        Assert.Equal("deleted-user", refreshService.RevokedUserId);
        Assert.Equal(familyId, refreshService.RevokedFamilyId);
        var cookie = Assert.Single(controller.Response.Headers["Set-Cookie"]);
        Assert.DoesNotContain("successor-raw", cookie);
        Assert.Contains("expires=", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Refresh_LockedOutUserAfterRotationRevokesFamilyAndClearsCookie()
    {
        var user = CreateUser();
        var familyId = Guid.NewGuid();
        var refreshService = new FakeRefreshTokenService(
            RefreshTokenOperationResult.Invalid(),
            RefreshTokenOperationResult.Success("successor-raw", familyId, Now.AddDays(20), user.Id));
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager(["User"], user, isLockedOut: true),
            new FakeAccessTokenIssuer(),
            refreshService,
            requestCookie: "presented-refresh-token");

        var action = await controller.Refresh(CancellationToken.None);

        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsType<UnauthorizedObjectResult>(action.Result).StatusCode);
        Assert.Equal(1, refreshService.RevokeCalls);
        Assert.Equal(user.Id, refreshService.RevokedUserId);
        Assert.Equal(familyId, refreshService.RevokedFamilyId);
        var cookie = Assert.Single(controller.Response.Headers["Set-Cookie"]);
        Assert.DoesNotContain("successor-raw", cookie);
        Assert.Contains("expires=", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Refresh_UnconfirmedUserAfterRotationRevokesFamilyAndClearsCookie()
    {
        var user = CreateUser();
        user.EmailConfirmed = false;
        var familyId = Guid.NewGuid();
        var refreshService = new FakeRefreshTokenService(
            RefreshTokenOperationResult.Invalid(),
            RefreshTokenOperationResult.Success("successor-raw", familyId, Now.AddDays(20), user.Id));
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager(["User"], user),
            new FakeAccessTokenIssuer(),
            refreshService,
            requestCookie: "presented-refresh-token");

        var action = await controller.Refresh(CancellationToken.None);

        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsType<UnauthorizedObjectResult>(action.Result).StatusCode);
        Assert.Equal(1, refreshService.RevokeCalls);
        Assert.Equal(user.Id, refreshService.RevokedUserId);
        Assert.Equal(familyId, refreshService.RevokedFamilyId);
        var cookie = Assert.Single(controller.Response.Headers["Set-Cookie"]);
        Assert.DoesNotContain("successor-raw", cookie);
        Assert.Contains("expires=", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Refresh_JwtFailureRevokesFamilyAndNeverSetsSuccessorCookie()
    {
        var refreshService = new FakeRefreshTokenService(
            RefreshTokenOperationResult.Invalid(),
            RefreshTokenOperationResult.Success("successor-raw", Guid.NewGuid(), Now.AddDays(20), "login-user-1"));
        var controller = CreateController(
            new FakeCredentialValidator(LoginCredentialValidationResult.InvalidCredentials),
            new TestUserManager([], CreateUser()),
            new FakeAccessTokenIssuer { Failure = new InvalidOperationException("sensitive detail") },
            refreshService,
            requestCookie: "presented-refresh-token");

        var action = await controller.Refresh(CancellationToken.None);

        Assert.Equal(StatusCodes.Status500InternalServerError, Assert.IsType<ObjectResult>(action.Result).StatusCode);
        Assert.Equal(1, refreshService.RevokeCalls);
        Assert.Equal("RefreshPostRotationFailed", refreshService.RevocationReason);
        var cookie = Assert.Single(controller.Response.Headers["Set-Cookie"]);
        Assert.DoesNotContain("successor-raw", cookie);
        Assert.DoesNotContain("sensitive detail", Assert.IsType<ProblemDetails>(Assert.IsType<ObjectResult>(action.Result).Value).Detail);
    }

    [Fact]
    public void AllowedOriginOptions_RequireExactNonWildcardConfiguredOrigins()
    {
        var validator = new AllowedOriginsOptionsValidator(new TestEnvironment { EnvironmentName = "Production" });
        Assert.True(validator.Validate(AllowedOriginsOptions.SectionName,
            new AllowedOriginsOptions { Origins = [TrustedOrigin] }).Succeeded);
        Assert.False(validator.Validate(AllowedOriginsOptions.SectionName,
            new AllowedOriginsOptions { Origins = [] }).Succeeded);
        Assert.False(validator.Validate(AllowedOriginsOptions.SectionName,
            new AllowedOriginsOptions { Origins = ["*"] }).Succeeded);
        Assert.False(validator.Validate(AllowedOriginsOptions.SectionName,
            new AllowedOriginsOptions { Origins = ["https://client.example.test/path"] }).Succeeded);
        Assert.False(validator.Validate(AllowedOriginsOptions.SectionName,
            new AllowedOriginsOptions { Origins = ["http://localhost:4200"] }).Succeeded);
        Assert.True(new AllowedOriginsOptionsValidator(new TestEnvironment { EnvironmentName = "Development" })
            .Validate(AllowedOriginsOptions.SectionName,
                new AllowedOriginsOptions { Origins = ["http://localhost:4200"] }).Succeeded);

        var originValidator = new AllowedOriginValidator(Options.Create(
            new AllowedOriginsOptions { Origins = [TrustedOrigin] }));
        Assert.True(originValidator.IsAllowed(TrustedOrigin));
        Assert.False(originValidator.IsAllowed("https://client.example.test.attacker.invalid"));
        Assert.False(originValidator.IsAllowed("null"));
        Assert.False(originValidator.IsAllowed(default));
        Assert.False(originValidator.IsAllowed(new Microsoft.Extensions.Primitives.StringValues(
            [TrustedOrigin, "https://attacker.invalid"])));
        Assert.NotNull(typeof(AuthController).GetMethod(nameof(AuthController.Login))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Cors.EnableCorsAttribute), inherit: true)
            .SingleOrDefault());
        Assert.NotNull(typeof(AuthController).GetMethod(nameof(AuthController.GetCsrfToken))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Cors.EnableCorsAttribute), inherit: true)
            .SingleOrDefault());
        Assert.NotNull(typeof(AuthController).GetMethod(nameof(AuthController.Refresh))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Cors.EnableCorsAttribute), inherit: true)
            .SingleOrDefault());
        Assert.NotNull(typeof(AuthController).GetMethod(nameof(AuthController.Logout))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Cors.EnableCorsAttribute), inherit: true).SingleOrDefault());
        Assert.NotNull(typeof(AuthController).GetMethod(nameof(AuthController.Logout))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), inherit: true).SingleOrDefault());
        var registerCors = typeof(AuthController).GetMethod(nameof(AuthController.Register))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Cors.EnableCorsAttribute), inherit: true)
            .Cast<Microsoft.AspNetCore.Cors.EnableCorsAttribute>()
            .SingleOrDefault();
        Assert.NotNull(registerCors);
        Assert.Equal(AllowedOriginsOptions.CorsPolicyName, registerCors.PolicyName);
        var meCors = typeof(AuthController).GetMethod(nameof(AuthController.Me))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Cors.EnableCorsAttribute), inherit: true)
            .Cast<Microsoft.AspNetCore.Cors.EnableCorsAttribute>()
            .SingleOrDefault();
        Assert.NotNull(meCors);
        Assert.Equal(AllowedOriginsOptions.CorsPolicyName, meCors.PolicyName);
        Assert.NotNull(typeof(AuthController).GetMethod(nameof(AuthController.Refresh))!
            .GetCustomAttributes(typeof(Microsoft.AspNetCore.Authorization.AllowAnonymousAttribute), inherit: true)
            .SingleOrDefault());
    }

    private static AuthController CreateController(
        FakeCredentialValidator credentialValidator,
        TestUserManager userManager,
        IAccessTokenIssuer accessTokenIssuer,
        FakeRefreshTokenService refreshTokenService,
        string environmentName = "Production",
        bool secureInDevelopment = true,
        string? origin = TrustedOrigin,
        string? requestCookie = "presented-refresh-token",
        FakeAntiforgery? antiforgery = null,
        bool includeCsrfRequestToken = true,
        ApplicationUser? storedUser = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        if (includeCsrfRequestToken)
        {
            context.Request.Headers["X-CSRF-TOKEN"] = CsrfRequestToken;
        }

        if (requestCookie is not null)
        {
            context.Request.Headers.Cookie = $"refreshToken={requestCookie}";
        }

        var controller = new AuthController(
            userManager,
            NullLogger<AuthController>.Instance,
            credentialValidator,
            accessTokenIssuer,
            refreshTokenService,
            antiforgery ?? new FakeAntiforgery(isValid: true),
            new AllowedOriginValidator(Options.Create(new AllowedOriginsOptions { Origins = [TrustedOrigin] })),
            Options.Create(new RefreshTokenCookieOptions { SecureInDevelopment = secureInDevelopment }),
            new TestEnvironment { EnvironmentName = environmentName })
        {
            ControllerContext = new ControllerContext { HttpContext = context },
        };
        return controller;
    }

    private static ApplicationUser CreateUser() => new()
    {
        Id = "login-user-1",
        Email = "ada@example.com",
        FullName = "Ada Lovelace",
        EmailConfirmed = true,
    };

    private static LoginRequest ValidRequest() => new() { Email = "ada@example.com", Password = "Valid!Password123" };

    private static JwtOptions CreateJwtOptions() => new()
    {
        Issuer = JwtOptionsValidator.ApprovedIssuer,
        Audience = JwtOptionsValidator.ApprovedAudience,
        AccessTokenLifetimeMinutes = JwtOptionsValidator.ApprovedAccessTokenLifetimeMinutes,
        SigningKey = Convert.ToBase64String(Enumerable.Range(1, 32).Select(value => (byte)value).ToArray()),
    };

    private sealed class FakeCredentialValidator(LoginCredentialValidationResult result) : ILoginCredentialValidationService
    {
        public Task<LoginCredentialValidationResult> ValidateAsync(string? email, string? password) => Task.FromResult(result);
    }

    private sealed class FakeAccessTokenIssuer : IAccessTokenIssuer
    {
        public Exception? Failure { get; init; }

        public Task<IssuedAccessToken> IssueAsync(ApplicationUser user, CancellationToken cancellationToken = default) =>
            IssueAsync(user, [], cancellationToken);

        public Task<IssuedAccessToken> IssueAsync(
            ApplicationUser user,
            IReadOnlyList<string> roles,
            CancellationToken cancellationToken = default)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            return Task.FromResult(new IssuedAccessToken("test-access-token", Now, Now.AddMinutes(15)));
        }
    }

    private sealed class FakeRefreshTokenService : IRefreshTokenService
    {
        private readonly RefreshTokenOperationResult createResult;
        private readonly RefreshTokenOperationResult rotateResult;

        public FakeRefreshTokenService(
            RefreshTokenOperationResult createResult,
            RefreshTokenOperationResult? rotateResult = null)
        {
            this.createResult = createResult;
            this.rotateResult = rotateResult ?? RefreshTokenOperationResult.Invalid();
        }

        public int CreateFamilyCalls { get; private set; }
        public string? CreatedForUserId { get; private set; }
        public int RotateCalls { get; private set; }
        public string? PresentedToken { get; private set; }
        public int LogoutCalls { get; private set; }
        public string? LogoutToken { get; private set; }
        public Exception? LogoutFailure { get; init; }
        public int RevokeCalls { get; private set; }
        public string? RevocationReason { get; private set; }
        public string? RevokedUserId { get; private set; }
        public Guid? RevokedFamilyId { get; private set; }

        public Task<RefreshTokenOperationResult> CreateFamilyAsync(string userId, CancellationToken cancellationToken = default)
        {
            CreateFamilyCalls++;
            CreatedForUserId = userId;
            return Task.FromResult(createResult);
        }

        public Task<RefreshTokenOperationResult> RotateAsync(string? presentedToken, CancellationToken cancellationToken = default)
        {
            RotateCalls++;
            PresentedToken = presentedToken;
            return Task.FromResult(rotateResult);
        }

        public Task<bool> RevokeFamilyAsync(
            string userId,
            Guid familyId,
            string reason,
            CancellationToken cancellationToken = default)
        {
            RevokeCalls++;
            RevocationReason = reason;
            RevokedUserId = userId;
            RevokedFamilyId = familyId;
            return Task.FromResult(true);
        }

        public Task<int> RevokeAllForUserAsync(
            string userId,
            string reason,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(0);

        public Task LogoutAsync(string? presentedToken, CancellationToken cancellationToken = default)
        {
            LogoutCalls++;
            LogoutToken = presentedToken;
            if (LogoutFailure is not null) throw LogoutFailure;
            return Task.CompletedTask;
        }
    }

    private sealed class TestUserManager(
        IList<string> roles,
        ApplicationUser? storedUser = null,
        bool isLockedOut = false) : UserManager<ApplicationUser>(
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
        public int GetRolesCalls { get; private set; }

        public override Task<IList<string>> GetRolesAsync(ApplicationUser user)
        {
            GetRolesCalls++;
            return Task.FromResult(roles);
        }

        public override Task<ApplicationUser?> FindByIdAsync(string userId) =>
            Task.FromResult(storedUser?.Id == userId ? storedUser : null);

        public override Task<bool> IsLockedOutAsync(ApplicationUser user) =>
            Task.FromResult(isLockedOut);
    }

    private sealed class FakeAntiforgery(bool isValid) : IAntiforgery
    {
        public int ValidateCalls { get; private set; }

        public AntiforgeryTokenSet GetAndStoreTokens(HttpContext httpContext) =>
            new(CsrfRequestToken, "cookie-token-must-not-be-exposed", "__RequestVerificationToken", "X-CSRF-TOKEN");

        public AntiforgeryTokenSet GetTokens(HttpContext httpContext) =>
            new(CsrfRequestToken, "cookie-token-must-not-be-exposed", "__RequestVerificationToken", "X-CSRF-TOKEN");

        public Task<bool> IsRequestValidAsync(HttpContext httpContext) => Task.FromResult(isValid);

        public Task ValidateRequestAsync(HttpContext httpContext)
        {
            ValidateCalls++;
            if (!isValid || httpContext.Request.Headers["X-CSRF-TOKEN"] != CsrfRequestToken)
            {
                throw new AntiforgeryValidationException("test validation failure");
            }

            return Task.CompletedTask;
        }

        public void SetCookieTokenAndHeader(HttpContext httpContext) { }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TestEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "AICompass.Api.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = string.Empty;
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class UnusedUserStore : IUserStore<ApplicationUser>
    {
        public Task<IdentityResult> CreateAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> UpdateAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> DeleteAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ApplicationUser?> FindByIdAsync(string userId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ApplicationUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetNormalizedUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetNormalizedUserNameAsync(ApplicationUser user, string? normalizedName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string> GetUserIdAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<string?> GetUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task SetUserNameAsync(ApplicationUser user, string? userName, CancellationToken cancellationToken) => throw new NotSupportedException();
        public void Dispose() { }
    }
}
