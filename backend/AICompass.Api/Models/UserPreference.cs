namespace AICompass.Api.Models;

public sealed class UserPreference
{
    public int Id { get; set; }

    public string UserId { get; set; } = string.Empty;

    public ApplicationUser User { get; set; } = null!;

    public bool OnboardingCompleted { get; set; }

    public bool OnboardingSkipped { get; set; }

    public bool BrowsingHistoryEnabled { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
