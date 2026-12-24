using System.ComponentModel.DataAnnotations;
using AICompass.Api.Models;

namespace AICompass.Api.Contracts;

public sealed class RegisterRequest
{
    [Required]
    [StringLength(ApplicationUser.FullNameMaxLength)]
    public string FullName { get; init; } = string.Empty;

    [Required]
    [EmailAddress]
    [StringLength(256)]
    public string Email { get; init; } = string.Empty;

    [Required]
    [StringLength(1024)]
    public string Password { get; init; } = string.Empty;
}
