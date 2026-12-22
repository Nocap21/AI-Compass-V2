using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class EmailOutboxMessageConfiguration : IEntityTypeConfiguration<EmailOutboxMessage>
{
    public void Configure(EntityTypeBuilder<EmailOutboxMessage> builder)
    {
        builder.ToTable("EmailOutboxMessages", table =>
        {
            table.HasCheckConstraint("CK_EmailOutboxMessages_AttemptCount", "[AttemptCount] >= 0");
            table.HasCheckConstraint("CK_EmailOutboxMessages_Status", "[Status] BETWEEN 0 AND 3");
            table.HasCheckConstraint("CK_EmailOutboxMessages_SentStatus", "([Status] = 2 AND [SentAt] IS NOT NULL) OR ([Status] <> 2 AND [SentAt] IS NULL)");
            table.HasCheckConstraint("CK_EmailOutboxMessages_CompletedStatus", "([Status] IN (2, 3) AND [CompletedAt] IS NOT NULL) OR ([Status] IN (0, 1) AND [CompletedAt] IS NULL)");
            table.HasCheckConstraint("CK_EmailOutboxMessages_ProcessingClaim", "([Status] = 1 AND [ClaimId] IS NOT NULL AND [ProcessingStartedAt] IS NOT NULL) OR ([Status] <> 1 AND [ClaimId] IS NULL AND [ProcessingStartedAt] IS NULL)");
        });

        builder.HasKey(message => message.Id);
        builder.Property(message => message.Recipient).HasMaxLength(256).IsRequired();
        builder.Property(message => message.MessageType).HasMaxLength(64).IsRequired();
        builder.Property(message => message.ProtectedPayload).HasColumnType("nvarchar(max)").IsRequired();
        builder.Property(message => message.Status).HasConversion<int>().IsRequired();
        builder.Property(message => message.AttemptCount).IsRequired();
        builder.Property(message => message.CreatedAt).IsRequired();
        builder.Property(message => message.NextAttemptAt).IsRequired();
        builder.Property(message => message.LastErrorSummary).HasMaxLength(256);
        builder.Property(message => message.CompletedAt);
        builder.Property(message => message.ClaimId);
        builder.HasIndex(message => new { message.Status, message.NextAttemptAt, message.CreatedAt })
            .HasDatabaseName("IX_EmailOutboxMessages_Pending");
        builder.HasIndex(message => new { message.Status, message.ProcessingStartedAt })
            .HasDatabaseName("IX_EmailOutboxMessages_Processing");
        builder.HasIndex(message => new { message.Status, message.CompletedAt })
            .HasDatabaseName("IX_EmailOutboxMessages_CompletedRetention");
    }
}
