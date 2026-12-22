namespace AICompass.Api.Models;

public sealed class UserBrowsingHistory
{
    public int Id { get; set; }

    public string UserId { get; set; } = string.Empty;

    public ApplicationUser User { get; set; } = null!;

    public int AiToolId { get; set; }

    public AiTool AiTool { get; set; } = null!;

    public DateTimeOffset ViewedAt { get; set; } = DateTimeOffset.UtcNow;
}
