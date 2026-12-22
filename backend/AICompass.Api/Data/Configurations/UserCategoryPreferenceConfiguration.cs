using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class UserCategoryPreferenceConfiguration : IEntityTypeConfiguration<UserCategoryPreference>
{
    public void Configure(EntityTypeBuilder<UserCategoryPreference> builder)
    {
        builder.ToTable("UserCategoryPreferences");

        builder.HasKey(pref => pref.Id);

        builder.Property(pref => pref.UserId).IsRequired();
        builder.Property(pref => pref.CategoryId).IsRequired();
        builder.Property(pref => pref.CreatedAt).IsRequired();

        builder.HasOne(pref => pref.User)
            .WithMany()
            .HasForeignKey(pref => pref.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(pref => pref.Category)
            .WithMany()
            .HasForeignKey(pref => pref.CategoryId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(pref => new { pref.UserId, pref.CategoryId })
            .IsUnique()
            .HasDatabaseName("UX_UserCategoryPreferences_UserId_CategoryId");

        builder.HasIndex(pref => pref.CategoryId)
            .HasDatabaseName("IX_UserCategoryPreferences_CategoryId");
    }
}
