using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class AcquisitionJobItemConfiguration : IEntityTypeConfiguration<AcquisitionJobItem>
{
    public void Configure(EntityTypeBuilder<AcquisitionJobItem> builder)
    {
        builder.ToTable("AcquisitionJobItems");

        builder.HasKey(item => item.Id);

        builder.Property(item => item.RawUrl)
            .IsRequired()
            .HasMaxLength(2048);

        builder.Property(item => item.NormalizedUrl)
            .HasMaxLength(2048);

        builder.Property(item => item.ExternalReferenceId)
            .HasMaxLength(256);

        builder.Property(item => item.Outcome)
            .HasConversion<string>()
            .IsRequired()
            .HasMaxLength(32);

        builder.Property(item => item.ErrorCode)
            .HasMaxLength(64);

        builder.Property(item => item.Message)
            .HasMaxLength(500);

        builder.Property(item => item.CreatedAt).IsRequired();

        builder.HasOne(item => item.AcquisitionJob)
            .WithMany(job => job.Items)
            .HasForeignKey(item => item.AcquisitionJobId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(item => item.AiTool)
            .WithMany()
            .HasForeignKey(item => item.AiToolId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(item => new { item.AcquisitionJobId, item.Outcome })
            .HasDatabaseName("IX_AcquisitionJobItems_JobId_Outcome");

        builder.HasIndex(item => item.AiToolId)
            .HasDatabaseName("IX_AcquisitionJobItems_AiToolId");
    }
}
