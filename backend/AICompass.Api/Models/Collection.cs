namespace AICompass.Api.Models;

public sealed class Collection
{
    public const int NameMaxLength = 120;
    public const int DescriptionMaxLength = 1000;

    public int Id { get; set; }

    public string UserId { get; set; } = string.Empty;

    public ApplicationUser User { get; set; } = null!;

    public string Name { get; set; } = string.Empty;

    public string? Description { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<CollectionItem> Items { get; set; } = [];
}
