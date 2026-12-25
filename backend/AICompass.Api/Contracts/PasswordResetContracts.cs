using System.ComponentModel.DataAnnotations;

namespace AICompass.Api.Contracts;

public sealed record ForgotPasswordRequest(
    [Required, EmailAddress, StringLength(256)] string Email);

public sealed record ResetPasswordRequest(
    [Required, StringLength(450)] string UserId,
    [Required, StringLength(4096)] string Token,
    [Required, StringLength(256)] string NewPassword);
