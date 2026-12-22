using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class BookmarkConfiguration : IEntityTypeConfiguration<Bookmark>
{
    public void Configure(EntityTypeBuilder<Bookmark> builder)
    {
        builder.ToTable("Bookmarks");

        builder.HasKey(bookmark => bookmark.Id);

        builder.Property(bookmark => bookmark.UserId)
            .IsRequired();

        builder.Property(bookmark => bookmark.AiToolId)
            .IsRequired();

        builder.Property(bookmark => bookmark.CreatedAt)
            .IsRequired();

        builder.HasOne(bookmark => bookmark.User)
            .WithMany()
            .HasForeignKey(bookmark => bookmark.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(bookmark => bookmark.AiTool)
            .WithMany()
            .HasForeignKey(bookmark => bookmark.AiToolId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(bookmark => new { bookmark.UserId, bookmark.AiToolId })
            .IsUnique()
            .HasDatabaseName("UX_Bookmarks_UserId_AiToolId");

        builder.HasIndex(bookmark => bookmark.AiToolId)
            .HasDatabaseName("IX_Bookmarks_AiToolId");
    }
}
