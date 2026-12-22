using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("Categories");

        builder.HasKey(category => category.Id);

        builder.Property(category => category.Name)
            .IsRequired()
            .HasMaxLength(120);

        builder.Property(category => category.Slug)
            .IsRequired()
            .HasMaxLength(160);

        builder.Property(category => category.Description)
            .HasMaxLength(2000);

        builder.Property(category => category.IsActive)
            .IsRequired()
            .HasDefaultValue(true);

        builder.Property(category => category.CreatedAt).IsRequired();

        builder.HasIndex(category => category.Slug)
            .IsUnique()
            .HasDatabaseName("UX_Categories_Slug");

        builder.HasIndex(category => category.Name)
            .HasDatabaseName("IX_Categories_Name");

        builder.HasMany(category => category.AiTools)
            .WithOne(tool => tool.Category)
            .HasForeignKey(tool => tool.CategoryId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
