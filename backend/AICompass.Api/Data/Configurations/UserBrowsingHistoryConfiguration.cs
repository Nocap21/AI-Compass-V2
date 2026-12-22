using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class UserBrowsingHistoryConfiguration : IEntityTypeConfiguration<UserBrowsingHistory>
{
    public void Configure(EntityTypeBuilder<UserBrowsingHistory> builder)
    {
        builder.ToTable("UserBrowsingHistory");

        builder.HasKey(entry => entry.Id);

        builder.Property(entry => entry.UserId).IsRequired();
        builder.Property(entry => entry.AiToolId).IsRequired();
        builder.Property(entry => entry.ViewedAt).IsRequired();

        builder.HasOne(entry => entry.User)
            .WithMany()
            .HasForeignKey(entry => entry.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(entry => entry.AiTool)
            .WithMany()
            .HasForeignKey(entry => entry.AiToolId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(entry => new { entry.UserId, entry.AiToolId })
            .IsUnique()
            .HasDatabaseName("UX_UserBrowsingHistory_UserId_AiToolId");

        builder.HasIndex(entry => new { entry.UserId, entry.ViewedAt })
            .HasDatabaseName("IX_UserBrowsingHistory_UserId_ViewedAt");
    }
}
