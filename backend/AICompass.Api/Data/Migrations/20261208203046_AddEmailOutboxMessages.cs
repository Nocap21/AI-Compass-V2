using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AICompass.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddEmailOutboxMessages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "EmailOutboxMessages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Recipient = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    MessageType = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ProtectedPayload = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastErrorSummary = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ProcessingStartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ClaimId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailOutboxMessages", x => x.Id);
                    table.CheckConstraint("CK_EmailOutboxMessages_AttemptCount", "[AttemptCount] >= 0");
                    table.CheckConstraint("CK_EmailOutboxMessages_CompletedStatus", "([Status] IN (2, 3) AND [CompletedAt] IS NOT NULL) OR ([Status] IN (0, 1) AND [CompletedAt] IS NULL)");
                    table.CheckConstraint("CK_EmailOutboxMessages_ProcessingClaim", "([Status] = 1 AND [ClaimId] IS NOT NULL AND [ProcessingStartedAt] IS NOT NULL) OR ([Status] <> 1 AND [ClaimId] IS NULL AND [ProcessingStartedAt] IS NULL)");
                    table.CheckConstraint("CK_EmailOutboxMessages_SentStatus", "([Status] = 2 AND [SentAt] IS NOT NULL) OR ([Status] <> 2 AND [SentAt] IS NULL)");
                    table.CheckConstraint("CK_EmailOutboxMessages_Status", "[Status] BETWEEN 0 AND 3");
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmailOutboxMessages_CompletedRetention",
                table: "EmailOutboxMessages",
                columns: new[] { "Status", "CompletedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_EmailOutboxMessages_Pending",
                table: "EmailOutboxMessages",
                columns: new[] { "Status", "NextAttemptAt", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_EmailOutboxMessages_Processing",
                table: "EmailOutboxMessages",
                columns: new[] { "Status", "ProcessingStartedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmailOutboxMessages");
        }
    }
}
