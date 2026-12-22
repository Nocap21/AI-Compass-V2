using AICompass.Api.Data;
using AICompass.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class RefreshTokenModelTests
{
    [Fact]
    public void RefreshToken_UsesApprovedColumnTypesAndConcurrencyToken()
    {
        using var context = CreateContext();
        var model = context.GetService<IDesignTimeModel>().Model;
        var entity = model.FindEntityType(typeof(RefreshToken))!;
        var table = StoreObjectIdentifier.Table("RefreshTokens", null);

        Assert.Equal("RefreshTokens", entity.GetTableName());
        Assert.Equal("uniqueidentifier", entity.FindProperty(nameof(RefreshToken.Id))!.GetColumnType());
        Assert.Equal("nvarchar(450)", entity.FindProperty(nameof(RefreshToken.UserId))!.GetColumnType());
        Assert.Equal("binary(32)", entity.FindProperty(nameof(RefreshToken.TokenHash))!.GetColumnType());
        var familyExpiresAt = entity.FindProperty(nameof(RefreshToken.FamilyExpiresAt))!;
        Assert.Equal("datetimeoffset(7)", familyExpiresAt.GetColumnType());
        Assert.False(familyExpiresAt.IsNullable);
        Assert.False(familyExpiresAt.IsColumnNullable(table));
        Assert.Equal("nvarchar(64)", entity.FindProperty(nameof(RefreshToken.RevocationReason))!.GetColumnType());

        var rowVersion = entity.FindProperty(nameof(RefreshToken.RowVersion))!;
        Assert.Equal("rowversion", rowVersion.GetColumnType());
        Assert.True(rowVersion.IsConcurrencyToken);
        Assert.Equal(ValueGenerated.OnAddOrUpdate, rowVersion.ValueGenerated);

        Assert.True(entity.FindProperty(nameof(RefreshToken.ConsumedAt))!.IsColumnNullable(table));
        Assert.True(entity.FindProperty(nameof(RefreshToken.RevokedAt))!.IsColumnNullable(table));
        Assert.True(entity.FindProperty(nameof(RefreshToken.ReplacedByTokenId))!.IsColumnNullable(table));
        Assert.True(entity.FindProperty(nameof(RefreshToken.RevocationReason))!.IsColumnNullable(table));
    }

    [Fact]
    public void RefreshToken_HasDistinctFamilyIndexesAndApprovedRelationships()
    {
        using var context = CreateContext();
        var entity = context.Model.FindEntityType(typeof(RefreshToken))!;
        var familyIndexes = entity.GetIndexes()
            .Where(index => index.Properties.Count == 1 && index.Properties[0].Name == nameof(RefreshToken.FamilyId))
            .ToArray();

        Assert.Contains(familyIndexes, index =>
            !index.IsUnique && index.GetDatabaseName() == "IX_RefreshTokens_FamilyId");
        Assert.Contains(familyIndexes, index =>
            index.IsUnique &&
            index.GetDatabaseName() == "UX_RefreshTokens_FamilyId_Active" &&
            index.GetFilter() == "[ConsumedAt] IS NULL AND [RevokedAt] IS NULL");
        Assert.Contains(entity.GetIndexes(), index =>
            index.IsUnique &&
            index.GetDatabaseName() == "UX_RefreshTokens_TokenHash" &&
            index.Properties.Single().Name == nameof(RefreshToken.TokenHash));

        var userForeignKey = entity.GetForeignKeys().Single(foreignKey =>
            foreignKey.Properties.Single().Name == nameof(RefreshToken.UserId));
        Assert.Equal(typeof(ApplicationUser), userForeignKey.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.NoAction, userForeignKey.DeleteBehavior);

        var replacementForeignKey = entity.GetForeignKeys().Single(foreignKey =>
            foreignKey.Properties.Single().Name == nameof(RefreshToken.ReplacedByTokenId));
        Assert.Equal(typeof(RefreshToken), replacementForeignKey.PrincipalEntityType.ClrType);
        Assert.Equal(DeleteBehavior.NoAction, replacementForeignKey.DeleteBehavior);
    }

    [Fact]
    public void RefreshToken_HasApprovedCheckConstraintsAndKeepsCatalogRelationships()
    {
        using var context = CreateContext();
        var model = context.GetService<IDesignTimeModel>().Model;
        var entity = model.FindEntityType(typeof(RefreshToken))!;
        var checkConstraints = entity.GetCheckConstraints().ToArray();

        Assert.Equal("[ExpiresAt] > [CreatedAt]", checkConstraints.Single(constraint => constraint.Name == "CK_RefreshTokens_ExpiresAfterCreated").Sql);
        Assert.Equal("[FamilyExpiresAt] > [CreatedAt]", checkConstraints.Single(constraint => constraint.Name == "CK_RefreshTokens_FamilyExpiresAfterCreated").Sql);
        Assert.Equal("[ExpiresAt] <= [FamilyExpiresAt]", checkConstraints.Single(constraint => constraint.Name == "CK_RefreshTokens_ExpiresAtWithinFamily").Sql);
        Assert.Equal("[ConsumedAt] IS NULL OR [ConsumedAt] >= [CreatedAt]", checkConstraints.Single(constraint => constraint.Name == "CK_RefreshTokens_ConsumedAtAfterCreated").Sql);
        Assert.Equal("[ReplacedByTokenId] IS NULL OR [ConsumedAt] IS NOT NULL", checkConstraints.Single(constraint => constraint.Name == "CK_RefreshTokens_ReplacedRequiresConsumed").Sql);
        Assert.Equal("[RevocationReason] IS NULL OR [RevokedAt] IS NOT NULL", checkConstraints.Single(constraint => constraint.Name == "CK_RefreshTokens_RevocationReasonRequiresRevoked").Sql);

        Assert.Equal("Categories", model.FindEntityType(typeof(Category))!.GetTableName());
        Assert.Equal("ToolSources", model.FindEntityType(typeof(ToolSource))!.GetTableName());
        Assert.Equal("AiTools", model.FindEntityType(typeof(AiTool))!.GetTableName());

        var toolForeignKeys = model.FindEntityType(typeof(AiTool))!.GetForeignKeys();
        Assert.All(toolForeignKeys, foreignKey => Assert.Equal(DeleteBehavior.SetNull, foreignKey.DeleteBehavior));
    }

    private static AICompassDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AICompassDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=AICompassModelOnly;Trusted_Connection=True")
            .Options;
        return new AICompassDbContext(options);
    }
}
