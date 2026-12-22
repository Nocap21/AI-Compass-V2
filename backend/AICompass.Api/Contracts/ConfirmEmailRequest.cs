using System.ComponentModel.DataAnnotations;

namespace AICompass.Api.Contracts;

public sealed class ConfirmEmailRequest
{
    [Required]
    [StringLength(450)]
    public string UserId { get; init; } = string.Empty;

    [Required]
    [StringLength(4096)]
    public string Token { get; init; } = string.Empty;
}
