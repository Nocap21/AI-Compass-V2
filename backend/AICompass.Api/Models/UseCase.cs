namespace AICompass.Api.Models;

public sealed class UseCase
{
    public const int NameMaxLength = 80;
    public const int SlugMaxLength = 100;
    public const int DescriptionMaxLength = 300;

    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Slug { get; set; } = string.Empty;

    public string? Description { get; set; }

    public int DisplayOrder { get; set; }
}
