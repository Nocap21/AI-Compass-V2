namespace AICompass.Api.Models;

public sealed class UserUseCasePreference
{
    public int Id { get; set; }

    public string UserId { get; set; } = string.Empty;

    public ApplicationUser User { get; set; } = null!;

    public int UseCaseId { get; set; }

    public UseCase UseCase { get; set; } = null!;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
