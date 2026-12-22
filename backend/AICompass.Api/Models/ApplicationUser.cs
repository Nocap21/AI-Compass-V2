using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;

namespace AICompass.Api.Models;

public sealed class ApplicationUser : IdentityUser
{
    public const int FullNameMaxLength = 200;

    [Required]
    [StringLength(FullNameMaxLength)]
    public string FullName { get; set; } = string.Empty;
}
