using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class CollectionConfiguration : IEntityTypeConfiguration<Collection>
{
    public void Configure(EntityTypeBuilder<Collection> builder)
    {
        builder.ToTable("Collections", table =>
        {
            table.HasCheckConstraint(
                "CK_Collections_UpdatedAtAfterCreated",
                "[UpdatedAt] >= [CreatedAt]");
        });

        builder.HasKey(collection => collection.Id);

        builder.Property(collection => collection.UserId)
            .IsRequired();

        builder.Property(collection => collection.Name)
            .IsRequired()
            .HasMaxLength(Collection.NameMaxLength);

        builder.Property(collection => collection.Description)
            .HasMaxLength(Collection.DescriptionMaxLength);

        builder.Property(collection => collection.CreatedAt)
            .IsRequired();

        builder.Property(collection => collection.UpdatedAt)
            .IsRequired();

        builder.HasOne(collection => collection.User)
            .WithMany()
            .HasForeignKey(collection => collection.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(collection => collection.Items)
            .WithOne(item => item.Collection)
            .HasForeignKey(item => item.CollectionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(collection => collection.UserId)
            .HasDatabaseName("IX_Collections_UserId");
    }
}
