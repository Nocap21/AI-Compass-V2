using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class AcquisitionJobConfiguration : IEntityTypeConfiguration<AcquisitionJob>
{
    public void Configure(EntityTypeBuilder<AcquisitionJob> builder)
    {
        builder.ToTable("AcquisitionJobs", table =>
        {
            table.HasCheckConstraint("CK_AcquisitionJobs_Status", "[Status] BETWEEN 0 AND 5");
            table.HasCheckConstraint("CK_AcquisitionJobs_AttemptCount", "[AttemptCount] >= 0");
            table.HasCheckConstraint(
                "CK_AcquisitionJobs_ProcessingClaim",
                "([Status] = 1 AND [ClaimId] IS NOT NULL AND [ProcessingStartedAt] IS NOT NULL) OR ([Status] <> 1 AND [ClaimId] IS NULL AND [ProcessingStartedAt] IS NULL)");
            table.HasCheckConstraint(
                "CK_AcquisitionJobs_Counters",
                "[DiscoveredCount] >= 0 AND [ProcessedCount] >= 0 AND [CreatedCount] >= 0 AND [DuplicateCount] >= 0 AND [InvalidCount] >= 0 AND [FailedCount] >= 0");
        });

        builder.HasKey(job => job.Id);

        builder.Property(job => job.JobType)
            .HasConversion<string>()
            .IsRequired()
            .HasMaxLength(32);

        builder.Property(job => job.TriggerType)
            .HasConversion<string>()
            .IsRequired()
            .HasMaxLength(32);

        builder.Property(job => job.Status)
            .HasConversion<int>()
            .IsRequired();

        builder.Property(job => job.AttemptCount)
            .IsRequired()
            .HasDefaultValue(0);

        builder.Property(job => job.NextAttemptAt).IsRequired();

        builder.Property(job => job.PayloadJson)
            .HasColumnType("nvarchar(max)");

        builder.Property(job => job.DiscoveredCount).IsRequired().HasDefaultValue(0);
        builder.Property(job => job.ProcessedCount).IsRequired().HasDefaultValue(0);
        builder.Property(job => job.CreatedCount).IsRequired().HasDefaultValue(0);
        builder.Property(job => job.DuplicateCount).IsRequired().HasDefaultValue(0);
        builder.Property(job => job.InvalidCount).IsRequired().HasDefaultValue(0);
        builder.Property(job => job.FailedCount).IsRequired().HasDefaultValue(0);

        builder.Property(job => job.CreatedByUserId)
            .HasMaxLength(450);

        builder.Property(job => job.CreatedAt).IsRequired();

        builder.Property(job => job.LastErrorSummary)
            .HasMaxLength(500);

        builder.Property(job => job.CancellationRequested)
            .IsRequired()
            .HasDefaultValue(false);

        builder.HasOne(job => job.Source)
            .WithMany(source => source.AcquisitionJobs)
            .HasForeignKey(job => job.SourceId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasOne(job => job.CreatedByUser)
            .WithMany()
            .HasForeignKey(job => job.CreatedByUserId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(job => new { job.Status, job.NextAttemptAt, job.CreatedAt })
            .HasDatabaseName("IX_AcquisitionJobs_Pending");

        builder.HasIndex(job => new { job.Status, job.ProcessingStartedAt })
            .HasDatabaseName("IX_AcquisitionJobs_Processing");

        builder.HasIndex(job => new { job.SourceId, job.Status })
            .HasDatabaseName("IX_AcquisitionJobs_Source_Status");

        builder.HasIndex(job => job.CreatedAt)
            .HasDatabaseName("IX_AcquisitionJobs_CreatedAt");
    }
}
