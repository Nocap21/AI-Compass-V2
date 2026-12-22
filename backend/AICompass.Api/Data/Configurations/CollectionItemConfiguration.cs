using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class CollectionItemConfiguration : IEntityTypeConfiguration<CollectionItem>
{
    public void Configure(EntityTypeBuilder<CollectionItem> builder)
    {
        builder.ToTable("CollectionItems");

        builder.HasKey(item => item.Id);

        builder.Property(item => item.CollectionId)
            .IsRequired();

        builder.Property(item => item.AiToolId)
            .IsRequired();

        builder.Property(item => item.AddedAt)
            .IsRequired();

        builder.HasOne(item => item.AiTool)
            .WithMany()
            .HasForeignKey(item => item.AiToolId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(item => new { item.CollectionId, item.AiToolId })
            .IsUnique()
            .HasDatabaseName("UX_CollectionItems_CollectionId_AiToolId");

        builder.HasIndex(item => item.AiToolId)
            .HasDatabaseName("IX_CollectionItems_AiToolId");
    }
}
