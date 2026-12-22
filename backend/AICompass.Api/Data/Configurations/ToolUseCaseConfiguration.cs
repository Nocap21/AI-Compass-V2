using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class ToolUseCaseConfiguration : IEntityTypeConfiguration<ToolUseCase>
{
    public void Configure(EntityTypeBuilder<ToolUseCase> builder)
    {
        builder.ToTable("ToolUseCases");

        builder.HasKey(entry => entry.Id);

        builder.Property(entry => entry.AiToolId).IsRequired();
        builder.Property(entry => entry.UseCaseId).IsRequired();

        builder.HasOne(entry => entry.AiTool)
            .WithMany(tool => tool.ToolUseCases)
            .HasForeignKey(entry => entry.AiToolId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(entry => entry.UseCase)
            .WithMany()
            .HasForeignKey(entry => entry.UseCaseId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(entry => new { entry.AiToolId, entry.UseCaseId })
            .IsUnique()
            .HasDatabaseName("UX_ToolUseCases_AiToolId_UseCaseId");

        builder.HasIndex(entry => entry.UseCaseId)
            .HasDatabaseName("IX_ToolUseCases_UseCaseId");
    }
}
