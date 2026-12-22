using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AICompass.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRefreshTokenFamilyExpiry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FamilyExpiresAt",
                table: "RefreshTokens",
                type: "datetimeoffset(7)",
                nullable: false);

            migrationBuilder.AddCheckConstraint(
                name: "CK_RefreshTokens_ExpiresAtWithinFamily",
                table: "RefreshTokens",
                sql: "[ExpiresAt] <= [FamilyExpiresAt]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_RefreshTokens_FamilyExpiresAfterCreated",
                table: "RefreshTokens",
                sql: "[FamilyExpiresAt] > [CreatedAt]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_RefreshTokens_ExpiresAtWithinFamily",
                table: "RefreshTokens");

            migrationBuilder.DropCheckConstraint(
                name: "CK_RefreshTokens_FamilyExpiresAfterCreated",
                table: "RefreshTokens");

            migrationBuilder.DropColumn(
                name: "FamilyExpiresAt",
                table: "RefreshTokens");
        }
    }
}
