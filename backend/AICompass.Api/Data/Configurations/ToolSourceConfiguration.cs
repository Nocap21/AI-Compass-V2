using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class ToolSourceConfiguration : IEntityTypeConfiguration<ToolSource>
{
    public void Configure(EntityTypeBuilder<ToolSource> builder)
    {
        builder.ToTable("ToolSources", table =>
        {
            table.HasCheckConstraint(
                "CK_ToolSources_ScheduleInterval",
                "[ScheduleIntervalMinutes] IS NULL OR [ScheduleIntervalMinutes] > 0");
            table.HasCheckConstraint(
                "CK_ToolSources_ScheduledRequiresInterval",
                "[IsScheduled] = 0 OR ([ScheduleIntervalMinutes] IS NOT NULL AND [ScheduleIntervalMinutes] > 0)");
            table.HasCheckConstraint(
                "CK_ToolSources_ConsecutiveFailures",
                "[ConsecutiveFailures] >= 0");
        });

        builder.HasKey(source => source.Id);

        builder.Property(source => source.Name)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(source => source.SourceType)
            .HasConversion<string>()
            .IsRequired()
            .HasMaxLength(32);

        builder.Property(source => source.BaseUrl)
            .IsRequired()
            .HasMaxLength(2048);

        builder.Property(source => source.IsActive)
            .IsRequired()
            .HasDefaultValue(true);

        builder.Property(source => source.IsScheduled)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(source => source.AdapterKey)
            .HasMaxLength(64);

        builder.Property(source => source.ConfigurationJson)
            .HasColumnType("nvarchar(max)");

        builder.Property(source => source.ConsecutiveFailures)
            .IsRequired()
            .HasDefaultValue(0);

        builder.Property(source => source.LastErrorSummary)
            .HasMaxLength(500);

        builder.Property(source => source.CreatedAt).IsRequired();

        builder.HasIndex(source => source.Name)
            .HasDatabaseName("IX_ToolSources_Name");

        builder.HasIndex(source => new { source.SourceType, source.IsActive })
            .HasDatabaseName("IX_ToolSources_SourceType_IsActive");

        builder.HasIndex(source => new { source.IsActive, source.IsScheduled, source.NextRunAt })
            .HasDatabaseName("IX_ToolSources_Schedule");

        builder.HasMany(source => source.AiTools)
            .WithOne(tool => tool.Source)
            .HasForeignKey(tool => tool.SourceId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
