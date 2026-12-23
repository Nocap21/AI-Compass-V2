using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class AiToolConfiguration : IEntityTypeConfiguration<AiTool>
{
    public void Configure(EntityTypeBuilder<AiTool> builder)
    {
        builder.ToTable("AiTools", table => table.HasCheckConstraint(
            "CK_AiTools_PublicationRequiresVerificationAndApproval",
            "[IsPublished] = 0 OR ([VerificationStatus] = N'Verified' AND [ApprovalStatus] = N'Approved')"));

        builder.HasKey(tool => tool.Id);

        builder.Property(tool => tool.Name)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(tool => tool.Slug)
            .IsRequired()
            .HasMaxLength(200);

        builder.Property(tool => tool.ShortDescription)
            .IsRequired()
            .HasMaxLength(500);

        builder.Property(tool => tool.Description)
            .HasMaxLength(4000);

        builder.Property(tool => tool.OfficialUrl)
            .IsRequired()
            .HasMaxLength(2048);

        builder.Property(tool => tool.NormalizedOfficialUrl)
            .HasMaxLength(2048);

        builder.Property(tool => tool.LogoUrl)
            .HasMaxLength(2048);

        builder.Property(tool => tool.ExternalReferenceId)
            .HasMaxLength(256);

        builder.Property(tool => tool.SourceUrl)
            .HasMaxLength(2048);

        builder.Property(tool => tool.AcquisitionMethod)
            .HasConversion<string>()
            .IsRequired()
            .HasMaxLength(32)
            .HasDefaultValue(AcquisitionMethod.Manual);

        builder.Property(tool => tool.VerificationStatus)
            .HasConversion<string>()
            .IsRequired()
            .HasMaxLength(32)
            .HasDefaultValue(VerificationStatus.Pending);

        builder.Property(tool => tool.ApprovalStatus)
            .HasConversion<string>()
            .IsRequired()
            .HasMaxLength(32)
            .HasDefaultValue(ApprovalStatus.Pending);

        builder.Property(tool => tool.IsPublished)
            .IsRequired()
            .HasDefaultValue(false);

        builder.Property(tool => tool.CreatedAt).IsRequired();

        builder.HasIndex(tool => tool.Slug)
            .IsUnique()
            .HasDatabaseName("UX_AiTools_Slug");

        builder.HasIndex(tool => tool.Name)
            .HasDatabaseName("IX_AiTools_Name");

        builder.HasIndex(tool => tool.CategoryId)
            .HasDatabaseName("IX_AiTools_CategoryId");

        builder.HasIndex(tool => tool.SourceId)
            .HasDatabaseName("IX_AiTools_SourceId");

        builder.HasIndex(tool => new { tool.SourceId, tool.ExternalReferenceId })
            .IsUnique()
            .HasFilter("[SourceId] IS NOT NULL AND [ExternalReferenceId] IS NOT NULL")
            .HasDatabaseName("UX_AiTools_Source_ExternalReferenceId");

        builder.HasIndex(tool => tool.NormalizedOfficialUrl)
            .IsUnique()
            .HasFilter("[NormalizedOfficialUrl] IS NOT NULL")
            .HasDatabaseName("UX_AiTools_NormalizedOfficialUrl");

        builder.HasIndex(tool => new
            {
                tool.VerificationStatus,
                tool.ApprovalStatus,
                tool.IsPublished,
            })
            .HasDatabaseName("IX_AiTools_PublicationStatus");
    }
}
