using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class UserPreferenceConfiguration : IEntityTypeConfiguration<UserPreference>
{
    public void Configure(EntityTypeBuilder<UserPreference> builder)
    {
        builder.ToTable("UserPreferences", table =>
        {
            table.HasCheckConstraint(
                "CK_UserPreferences_UpdatedAtAfterCreated",
                "[UpdatedAt] >= [CreatedAt]");
        });

        builder.HasKey(pref => pref.Id);

        builder.Property(pref => pref.UserId).IsRequired();
        builder.Property(pref => pref.OnboardingCompleted).IsRequired().HasDefaultValue(false);
        builder.Property(pref => pref.OnboardingSkipped).IsRequired().HasDefaultValue(false);
        builder.Property(pref => pref.BrowsingHistoryEnabled).IsRequired().HasDefaultValue(false);
        builder.Property(pref => pref.CreatedAt).IsRequired();
        builder.Property(pref => pref.UpdatedAt).IsRequired();

        builder.HasOne(pref => pref.User)
            .WithMany()
            .HasForeignKey(pref => pref.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(pref => pref.UserId)
            .IsUnique()
            .HasDatabaseName("UX_UserPreferences_UserId");
    }
}
