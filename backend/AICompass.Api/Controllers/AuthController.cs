using System.IdentityModel.Tokens.Jwt;
using AICompass.Api.Authentication;
using AICompass.Api.Configuration;
using AICompass.Api.Contracts;
using AICompass.Api.Models;
using AICompass.Api.Services;
using AICompass.Api.Services.RefreshTokens;
using AICompass.Api.Email;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;

namespace AICompass.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(
    UserManager<ApplicationUser> userManager,
    ILogger<AuthController> logger,
    ILoginCredentialValidationService loginCredentialValidationService,
    IAccessTokenIssuer accessTokenIssuer,
    IRefreshTokenService refreshTokenService,
    IAntiforgery antiforgery,
    AllowedOriginValidator allowedOriginValidator,
    IOptions<RefreshTokenCookieOptions> refreshTokenCookieOptions,
    IWebHostEnvironment environment,
    IRegistrationService? registrationService = null,
    IEmailConfirmationResendService? resendConfirmationService = null,
    IPasswordResetService? passwordResetService = null) : ControllerBase
{
    private const string RefreshTokenCookieName = "refreshToken";
    private const string LoginCompensationReason = "LoginAccessTokenIssuanceFailed";
    private const string RefreshCompensationReason = "RefreshPostRotationFailed";

    [Authorize]
    [EnableCors(AllowedOriginsOptions.CorsPolicyName)]
    [HttpGet("me")]
    [ProducesResponseType<CurrentUserResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public ActionResult<CurrentUserResponse> Me()
    {
        var userId = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        var email = User.FindFirst(JwtRegisteredClaimNames.Email)?.Value;
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(email))
        {
            return Unauthorized();
        }

        var roles = User.FindAll(JwtClaimTypes.Role)
            .Select(claim => claim.Value)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        return Ok(new CurrentUserResponse(userId, email, roles));
    }

    [EnableCors(AllowedOriginsOptions.CorsPolicyName)]
    [EnableRateLimiting("LoginAttempts")]
    [HttpPost("login")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var credentialResult = await loginCredentialValidationService.ValidateAsync(request.Email, request.Password);
        if (!credentialResult.Succeeded || credentialResult.User is null)
        {
            return Unauthorized(new ProblemDetails
            {
                Status = StatusCodes.Status401Unauthorized,
                Title = "Invalid credentials",
                Detail = "The email or password is incorrect.",
            });
        }

        var user = credentialResult.User;
        var roles = (await userManager.GetRolesAsync(user))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        var familyResult = await refreshTokenService.CreateFamilyAsync(user.Id, cancellationToken);
        if (familyResult.Status != RefreshTokenOperationStatus.Succeeded ||
            familyResult.RawToken is null ||
            familyResult.FamilyId is null ||
            familyResult.ExpiresAt is null)
        {
            if (familyResult.FamilyId is { } incompleteFamilyId)
            {
                await TryRevokeLoginFamilyAsync(user.Id, incompleteFamilyId);
            }

            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Login is temporarily unavailable",
                detail: "The login could not be completed at this time.");
        }

        IssuedAccessToken issuedAccessToken;
        try
        {
            issuedAccessToken = await accessTokenIssuer.IssueAsync(user, roles, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await TryRevokeLoginFamilyAsync(user.Id, familyResult.FamilyId.Value);
            throw;
        }
        catch (Exception)
        {
            logger.LogError("Access-token issuance failed after creating a login refresh-token family.");
            await TryRevokeLoginFamilyAsync(user.Id, familyResult.FamilyId.Value);
            return Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "Login could not be completed",
                detail: "An unexpected error occurred while signing in.");
        }

        SetRefreshTokenCookie(familyResult.RawToken, familyResult.ExpiresAt.Value);

        var expiresIn = (int)(issuedAccessToken.ExpiresAt - issuedAccessToken.IssuedAt).TotalSeconds;
        return Ok(new LoginResponse(
            issuedAccessToken.Token,
            expiresIn,
            new LoginUserResponse(user.Id, user.FullName, user.Email!, roles)));
    }

    /// <remarks>
    /// The client must discard its access token. Logout revokes refresh capability only;
    /// an already-issued access token remains valid until its expiry.
    /// </remarks>
    [AllowAnonymous]
    [EnableCors(AllowedOriginsOptions.CorsPolicyName)]
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (!allowedOriginValidator.IsAllowed(Request.Headers.Origin))
        {
            return Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Request could not be validated",
                detail: "The request origin is not allowed.");
        }

        try
        {
            await antiforgery.ValidateRequestAsync(HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Request could not be validated",
                detail: "The request could not be validated.");
        }

        Request.Cookies.TryGetValue(RefreshTokenCookieName, out var presentedToken);
        try
        {
            await refreshTokenService.LogoutAsync(presentedToken, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError("Refresh-token family revocation failed during logout.");
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Logout is temporarily unavailable",
                detail: "The session could not be ended at this time.");
        }

        ClearRefreshTokenCookie();
        return NoContent();
    }

    [AllowAnonymous]
    [EnableCors(AllowedOriginsOptions.CorsPolicyName)]
    [HttpGet("csrf")]
    [ProducesResponseType<CsrfTokenResponse>(StatusCodes.Status200OK)]
    public ActionResult<CsrfTokenResponse> GetCsrfToken()
    {
        Response.Headers.CacheControl = "no-store";
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new CsrfTokenResponse(tokens.RequestToken!));
    }

    [AllowAnonymous]
    [EnableCors(AllowedOriginsOptions.CorsPolicyName)]
    [HttpPost("refresh")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<LoginResponse>> Refresh(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (!allowedOriginValidator.IsAllowed(Request.Headers.Origin))
        {
            return Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Request could not be validated",
                detail: "The request origin is not allowed.");
        }

        try
        {
            await antiforgery.ValidateRequestAsync(HttpContext);
        }
        catch (AntiforgeryValidationException)
        {
            return Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Request could not be validated",
                detail: "The request could not be validated.");
        }

        if (!Request.Cookies.TryGetValue(RefreshTokenCookieName, out var presentedToken) ||
            string.IsNullOrEmpty(presentedToken))
        {
            ClearRefreshTokenCookie();
            return InvalidRefreshCredentials();
        }

        var rotation = await refreshTokenService.RotateAsync(presentedToken, cancellationToken);
        if (rotation.Status == RefreshTokenOperationStatus.ConcurrencyConflict)
        {
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Refresh is temporarily unavailable",
                detail: "The session could not be refreshed at this time.");
        }

        if (rotation.Status != RefreshTokenOperationStatus.Succeeded)
        {
            ClearRefreshTokenCookie();
            return InvalidRefreshCredentials();
        }

        if (rotation.RawToken is null ||
            rotation.FamilyId is null ||
            rotation.UserId is null ||
            rotation.ExpiresAt is null)
        {
            await CompensateFailedRefreshAsync(rotation.UserId, rotation.FamilyId);
            ClearRefreshTokenCookie();
            logger.LogError("Refresh-token rotation returned incomplete session information.");
            return RefreshFailed();
        }

        try
        {
            var user = await userManager.FindByIdAsync(rotation.UserId);
            if (user is null ||
                !user.EmailConfirmed ||
                await userManager.IsLockedOutAsync(user))
            {
                await CompensateFailedRefreshAsync(rotation.UserId, rotation.FamilyId);
                ClearRefreshTokenCookie();
                return InvalidRefreshCredentials();
            }

            var roles = (await userManager.GetRolesAsync(user))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
            var issuedAccessToken = await accessTokenIssuer.IssueAsync(user, roles, cancellationToken);

            SetRefreshTokenCookie(rotation.RawToken, rotation.ExpiresAt.Value);
            var expiresIn = (int)(issuedAccessToken.ExpiresAt - issuedAccessToken.IssuedAt).TotalSeconds;
            return Ok(new LoginResponse(
                issuedAccessToken.Token,
                expiresIn,
                new LoginUserResponse(user.Id, user.FullName, user.Email!, roles)));
        }
        catch (OperationCanceledException)
        {
            await CompensateFailedRefreshAsync(rotation.UserId, rotation.FamilyId);
            ClearRefreshTokenCookie();
            throw;
        }
        catch (Exception)
        {
            await CompensateFailedRefreshAsync(rotation.UserId, rotation.FamilyId);
            ClearRefreshTokenCookie();
            logger.LogError("Post-rotation login processing failed.");
            return RefreshFailed();
        }
    }

    [EnableCors(AllowedOriginsOptions.CorsPolicyName)]
    [EnableRateLimiting("RegistrationAttempts")]
    [HttpPost("register")]
    [ProducesResponseType<RegistrationAcceptedResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<ActionResult<RegistrationAcceptedResponse>> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        if (registrationService is null)
            return RegistrationUnavailable();

        var result = await registrationService.RegisterAsync(request, cancellationToken);
        if (result.Status == RegistrationStatus.Accepted)
        {
            Response.Headers.CacheControl = "no-store";
            return Accepted(new RegistrationAcceptedResponse(
                "If the address can receive email, confirmation instructions will be sent."));
        }

        if (result.Status == RegistrationStatus.Unavailable)
            return RegistrationUnavailable();

        var validationErrors = MapValidationErrors(result.Errors ?? []);
        if (validationErrors.Count > 0)
        {
            return BadRequest(new ValidationProblemDetails(validationErrors));
        }

        logger.LogWarning("Identity returned an unrecognized registration error.");
        return Problem(
            statusCode: StatusCodes.Status500InternalServerError,
            title: "Registration could not be completed",
            detail: "An unexpected error occurred while creating the account.");
    }

    [EnableCors(AllowedOriginsOptions.CorsPolicyName)]
    [EnableRateLimiting("ConfirmEmailAttempts")]
    [HttpPost("confirm-email")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ConfirmEmail(ConfirmEmailRequest request)
    {
        Response.Headers.CacheControl = "no-store";
        var user = await userManager.FindByIdAsync(request.UserId);
        if (user is null || user.EmailConfirmed)
            return ConfirmationRejected();

        var result = await userManager.ConfirmEmailAsync(user, request.Token);
        if (!result.Succeeded)
            return ConfirmationRejected();

        return Ok(new { Message = "Email confirmation completed." });
    }

    [EnableCors(AllowedOriginsOptions.CorsPolicyName)]
    [EnableRateLimiting("ResendConfirmationAttempts")]
    [HttpPost("resend-confirmation")]
    [ProducesResponseType<RegistrationAcceptedResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<RegistrationAcceptedResponse>> ResendConfirmation(
        ResendConfirmationRequest request,
        CancellationToken cancellationToken)
    {
        if (resendConfirmationService is null)
            return RegistrationUnavailable();

        var result = await resendConfirmationService.ResendAsync(request, cancellationToken);
        if (result.Status == RegistrationStatus.Unavailable)
            return RegistrationUnavailable();

        Response.Headers.CacheControl = "no-store";
        return Accepted(new RegistrationAcceptedResponse(
            "If the address can receive email, confirmation instructions will be sent."));
    }

    [EnableCors(AllowedOriginsOptions.CorsPolicyName)]
    [EnableRateLimiting("PasswordResetAttempts")]
    [HttpPost("forgot-password")]
    [ProducesResponseType<RegistrationAcceptedResponse>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<RegistrationAcceptedResponse>> ForgotPassword(
        ForgotPasswordRequest request,
        CancellationToken cancellationToken)
    {
        if (passwordResetService is null)
            return PasswordResetUnavailable();

        await passwordResetService.RequestResetAsync(request, cancellationToken);
        Response.Headers.CacheControl = "no-store";
        return Accepted(new RegistrationAcceptedResponse(
            "If the account exists and is eligible, password reset instructions will be sent."));
    }

    [EnableCors(AllowedOriginsOptions.CorsPolicyName)]
    [EnableRateLimiting("PasswordResetAttempts")]
    [HttpPost("reset-password")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> ResetPassword(
        ResetPasswordRequest request,
        CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        if (passwordResetService is null)
            return PasswordResetUnavailable();

        var result = await passwordResetService.ResetPasswordAsync(request, cancellationToken);
        if (result.Outcome == PasswordResetOutcome.Succeeded)
        {
            return Ok(new { Message = "Password reset completed." });
        }

        if (result.Outcome == PasswordResetOutcome.ValidationFailed)
        {
            return BadRequest(new ValidationProblemDetails(new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
            {
                [nameof(ResetPasswordRequest.NewPassword)] = ["Password does not meet the required security requirements."],
            }));
        }

        return BadRequest(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Password reset could not be completed",
            Detail = "The password reset request is invalid or no longer usable.",
        });
    }

    [Authorize]
    [EnableCors(AllowedOriginsOptions.CorsPolicyName)]
    [HttpPost("logout-all")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> LogoutAll(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        var userId = User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
        if (string.IsNullOrWhiteSpace(userId))
        {
            return Unauthorized();
        }

        try
        {
            await refreshTokenService.RevokeAllForUserAsync(userId, "LogoutAll", cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError("All-session refresh-token revocation failed during logout-all.");
            return Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Logout is temporarily unavailable",
                detail: "Sessions could not be ended at this time.");
        }

        ClearRefreshTokenCookie();
        return NoContent();
    }

    private ObjectResult PasswordResetUnavailable() => Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Password reset is temporarily unavailable",
        detail: "Password reset cannot be completed at this time.");

    private BadRequestObjectResult ConfirmationRejected() => BadRequest(new ProblemDetails
    {
        Status = StatusCodes.Status400BadRequest,
        Title = "Confirmation could not be completed",
        Detail = "The confirmation request is invalid or no longer usable.",
    });

    private ObjectResult RegistrationUnavailable() => Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Registration is temporarily unavailable",
        detail: "Account registration cannot be completed at this time.");

    private async Task TryRevokeLoginFamilyAsync(string userId, Guid familyId)
    {
        try
        {
            if (!await refreshTokenService.RevokeFamilyAsync(
                    userId,
                    familyId,
                    LoginCompensationReason,
                    CancellationToken.None))
            {
                logger.LogError("A login refresh-token family could not be revoked after login failed.");
            }
        }
        catch (Exception)
        {
            logger.LogError("A login refresh-token family could not be revoked after login failed.");
        }
    }

    private async Task CompensateFailedRefreshAsync(string? userId, Guid? familyId)
    {
        if (string.IsNullOrWhiteSpace(userId) || familyId is null)
        {
            logger.LogError("A refresh-token family could not be identified for post-rotation compensation.");
            return;
        }

        try
        {
            if (!await refreshTokenService.RevokeFamilyAsync(
                    userId,
                    familyId.Value,
                    RefreshCompensationReason,
                    CancellationToken.None))
            {
                logger.LogError("A refresh-token family could not be revoked after refresh failed.");
            }
        }
        catch (Exception)
        {
            logger.LogError("A refresh-token family could not be revoked after refresh failed.");
        }
    }

    private void SetRefreshTokenCookie(string rawToken, DateTimeOffset expiresAt) =>
        Response.Cookies.Append(RefreshTokenCookieName, rawToken, CreateRefreshCookieOptions(expiresAt));

    private void ClearRefreshTokenCookie() =>
        Response.Cookies.Delete(RefreshTokenCookieName, CreateRefreshCookieOptions(expiresAt: null));

    private CookieOptions CreateRefreshCookieOptions(DateTimeOffset? expiresAt) => new()
    {
        HttpOnly = true,
        Secure = !environment.IsDevelopment() || refreshTokenCookieOptions.Value.SecureInDevelopment || Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        Path = "/api/auth",
        Expires = expiresAt,
    };

    private UnauthorizedObjectResult InvalidRefreshCredentials() => Unauthorized(new ProblemDetails
    {
        Status = StatusCodes.Status401Unauthorized,
        Title = "Invalid session",
        Detail = "The session is invalid or unavailable.",
    });

    private ObjectResult RefreshFailed() => Problem(
        statusCode: StatusCodes.Status500InternalServerError,
        title: "Refresh could not be completed",
        detail: "An unexpected error occurred while refreshing the session.");

    private static Dictionary<string, string[]> MapValidationErrors(IEnumerable<IdentityError> errors)
    {
        var mapped = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var identityErrors = errors.ToArray();

        if (identityErrors.Any(error => error.Code == "InvalidFullName"))
        {
            mapped[nameof(RegisterRequest.FullName)] =
                [$"Full name is required and must be at most {ApplicationUser.FullNameMaxLength} characters."];
        }

        if (identityErrors.Any(error => error.Code.StartsWith("Password", StringComparison.Ordinal)))
        {
            mapped[nameof(RegisterRequest.Password)] =
                ["Password does not meet the required security requirements."];
        }

        if (identityErrors.Any(error => error.Code is "InvalidEmail" or "InvalidUserName"))
        {
            mapped[nameof(RegisterRequest.Email)] = ["Enter a valid email address."];
        }

        return mapped;
    }

}
