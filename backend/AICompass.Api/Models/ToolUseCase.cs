namespace AICompass.Api.Models;

public sealed class ToolUseCase
{
    public int Id { get; set; }

    public int AiToolId { get; set; }

    public AiTool AiTool { get; set; } = null!;

    public int UseCaseId { get; set; }

    public UseCase UseCase { get; set; } = null!;
}
