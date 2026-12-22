using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class UserUseCasePreferenceConfiguration : IEntityTypeConfiguration<UserUseCasePreference>
{
    public void Configure(EntityTypeBuilder<UserUseCasePreference> builder)
    {
        builder.ToTable("UserUseCasePreferences");

        builder.HasKey(pref => pref.Id);

        builder.Property(pref => pref.UserId).IsRequired();
        builder.Property(pref => pref.UseCaseId).IsRequired();
        builder.Property(pref => pref.CreatedAt).IsRequired();

        builder.HasOne(pref => pref.User)
            .WithMany()
            .HasForeignKey(pref => pref.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(pref => pref.UseCase)
            .WithMany()
            .HasForeignKey(pref => pref.UseCaseId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(pref => new { pref.UserId, pref.UseCaseId })
            .IsUnique()
            .HasDatabaseName("UX_UserUseCasePreferences_UserId_UseCaseId");

        builder.HasIndex(pref => pref.UseCaseId)
            .HasDatabaseName("IX_UserUseCasePreferences_UseCaseId");
    }
}
