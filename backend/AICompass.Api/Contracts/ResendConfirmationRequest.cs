using System.ComponentModel.DataAnnotations;

namespace AICompass.Api.Contracts;

public sealed class ResendConfirmationRequest
{
    [Required]
    [EmailAddress]
    [StringLength(256)]
    public string Email { get; init; } = string.Empty;
}
