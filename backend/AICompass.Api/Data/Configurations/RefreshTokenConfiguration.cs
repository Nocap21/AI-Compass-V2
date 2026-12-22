using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AICompass.Api.Data.Configurations;

public sealed class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> builder)
    {
        builder.ToTable("RefreshTokens", table =>
        {
            table.HasCheckConstraint(
                "CK_RefreshTokens_ExpiresAfterCreated",
                "[ExpiresAt] > [CreatedAt]");
            table.HasCheckConstraint(
                "CK_RefreshTokens_FamilyExpiresAfterCreated",
                "[FamilyExpiresAt] > [CreatedAt]");
            table.HasCheckConstraint(
                "CK_RefreshTokens_ExpiresAtWithinFamily",
                "[ExpiresAt] <= [FamilyExpiresAt]");
            table.HasCheckConstraint(
                "CK_RefreshTokens_ConsumedAtAfterCreated",
                "[ConsumedAt] IS NULL OR [ConsumedAt] >= [CreatedAt]");
            table.HasCheckConstraint(
                "CK_RefreshTokens_ReplacedRequiresConsumed",
                "[ReplacedByTokenId] IS NULL OR [ConsumedAt] IS NOT NULL");
            table.HasCheckConstraint(
                "CK_RefreshTokens_RevocationReasonRequiresRevoked",
                "[RevocationReason] IS NULL OR [RevokedAt] IS NOT NULL");
        });

        builder.HasKey(token => token.Id);

        builder.Property(token => token.UserId)
            .IsRequired();

        builder.Property(token => token.TokenHash)
            .IsRequired()
            .HasColumnType("binary(32)");

        builder.Property(token => token.FamilyId)
            .IsRequired();

        builder.Property(token => token.CreatedAt)
            .IsRequired();

        builder.Property(token => token.FamilyExpiresAt)
            .IsRequired()
            .HasColumnType("datetimeoffset(7)");

        builder.Property(token => token.ExpiresAt)
            .IsRequired();

        builder.Property(token => token.RevocationReason)
            .HasMaxLength(64);

        builder.Property(token => token.RowVersion)
            .IsRowVersion();

        builder.HasOne(token => token.User)
            .WithMany()
            .HasForeignKey(token => token.UserId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasOne(token => token.ReplacedByToken)
            .WithMany()
            .HasForeignKey(token => token.ReplacedByTokenId)
            .OnDelete(DeleteBehavior.NoAction);

        builder.HasIndex(token => token.TokenHash)
            .IsUnique()
            .HasDatabaseName("UX_RefreshTokens_TokenHash");

        builder.HasIndex(token => token.FamilyId, "FamilyIdLookup")
            .HasDatabaseName("IX_RefreshTokens_FamilyId");

        builder.HasIndex(token => token.FamilyId, "FamilyIdActive")
            .IsUnique()
            .HasFilter("[ConsumedAt] IS NULL AND [RevokedAt] IS NULL")
            .HasDatabaseName("UX_RefreshTokens_FamilyId_Active");
    }
}
