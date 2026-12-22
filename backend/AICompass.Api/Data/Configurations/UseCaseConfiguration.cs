using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class UseCaseConfiguration : IEntityTypeConfiguration<UseCase>
{
    public void Configure(EntityTypeBuilder<UseCase> builder)
    {
        builder.ToTable("UseCases");

        builder.HasKey(useCase => useCase.Id);

        builder.Property(useCase => useCase.Name)
            .IsRequired()
            .HasMaxLength(UseCase.NameMaxLength);

        builder.Property(useCase => useCase.Slug)
            .IsRequired()
            .HasMaxLength(UseCase.SlugMaxLength);

        builder.Property(useCase => useCase.Description)
            .HasMaxLength(UseCase.DescriptionMaxLength);

        builder.Property(useCase => useCase.DisplayOrder)
            .IsRequired()
            .HasDefaultValue(0);

        builder.HasIndex(useCase => useCase.Slug)
            .IsUnique()
            .HasDatabaseName("UX_UseCases_Slug");

        builder.HasData(
            new UseCase { Id = 1, Name = "Content Creation", Slug = "content-creation", Description = "Generate articles, social posts, marketing copy, and multimedia.", DisplayOrder = 1 },
            new UseCase { Id = 2, Name = "Coding", Slug = "coding", Description = "Write, review, debug, and refactor software.", DisplayOrder = 2 },
            new UseCase { Id = 3, Name = "Research", Slug = "research", Description = "Synthesize sources, papers, and web knowledge.", DisplayOrder = 3 },
            new UseCase { Id = 4, Name = "Learning", Slug = "learning", Description = "Study concepts, practice skills, and get tutoring.", DisplayOrder = 4 },
            new UseCase { Id = 5, Name = "Automation", Slug = "automation", Description = "Automate repetitive workflows and integrations.", DisplayOrder = 5 },
            new UseCase { Id = 6, Name = "Design", Slug = "design", Description = "Create UI mockups, graphics, and visual assets.", DisplayOrder = 6 },
            new UseCase { Id = 7, Name = "Productivity", Slug = "productivity", Description = "Organize tasks, notes, meetings, and daily work.", DisplayOrder = 7 },
            new UseCase { Id = 8, Name = "Writing", Slug = "writing", Description = "Draft, edit, proofread, and polish written communication.", DisplayOrder = 8 },
            new UseCase { Id = 9, Name = "Data Analysis", Slug = "data-analysis", Description = "Analyze datasets, build charts, and surface insights.", DisplayOrder = 9 }
        );
    }
}
