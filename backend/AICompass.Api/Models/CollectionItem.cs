namespace AICompass.Api.Models;

public sealed class CollectionItem
{
    public int Id { get; set; }

    public int CollectionId { get; set; }

    public Collection Collection { get; set; } = null!;

    public int AiToolId { get; set; }

    public AiTool AiTool { get; set; } = null!;

    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.UtcNow;
}
