using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AICompass.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddAutomatedAcquisitionPipeline : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AdapterKey",
                table: "ToolSources",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConfigurationJson",
                table: "ToolSources",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ConsecutiveFailures",
                table: "ToolSources",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsScheduled",
                table: "ToolSources",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "LastErrorSummary",
                table: "ToolSources",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastSuccessAt",
                table: "ToolSources",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextRunAt",
                table: "ToolSources",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ScheduleIntervalMinutes",
                table: "ToolSources",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NormalizedOfficialUrl",
                table: "AiTools",
                type: "nvarchar(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AcquisitionJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceId = table.Column<int>(type: "int", nullable: true),
                    JobType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    TriggerType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ClaimId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ProcessingStartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AttemptCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    NextAttemptAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PayloadJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    DiscoveredCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    ProcessedCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    CreatedCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    DuplicateCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    InvalidCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    FailedCount = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    CreatedByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CompletedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LastErrorSummary = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CancellationRequested = table.Column<bool>(type: "bit", nullable: false, defaultValue: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcquisitionJobs", x => x.Id);
                    table.CheckConstraint("CK_AcquisitionJobs_AttemptCount", "[AttemptCount] >= 0");
                    table.CheckConstraint("CK_AcquisitionJobs_Counters", "[DiscoveredCount] >= 0 AND [ProcessedCount] >= 0 AND [CreatedCount] >= 0 AND [DuplicateCount] >= 0 AND [InvalidCount] >= 0 AND [FailedCount] >= 0");
                    table.CheckConstraint("CK_AcquisitionJobs_ProcessingClaim", "([Status] = 1 AND [ClaimId] IS NOT NULL AND [ProcessingStartedAt] IS NOT NULL) OR ([Status] <> 1 AND [ClaimId] IS NULL AND [ProcessingStartedAt] IS NULL)");
                    table.CheckConstraint("CK_AcquisitionJobs_Status", "[Status] BETWEEN 0 AND 5");
                    table.ForeignKey(
                        name: "FK_AcquisitionJobs_AspNetUsers_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_AcquisitionJobs_ToolSources_SourceId",
                        column: x => x.SourceId,
                        principalTable: "ToolSources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "AcquisitionJobItems",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AcquisitionJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RawUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: false),
                    NormalizedUrl = table.Column<string>(type: "nvarchar(2048)", maxLength: 2048, nullable: true),
                    ExternalReferenceId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Outcome = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    AiToolId = table.Column<int>(type: "int", nullable: true),
                    HttpStatusCode = table.Column<int>(type: "int", nullable: true),
                    ErrorCode = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    Message = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ProcessedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AcquisitionJobItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AcquisitionJobItems_AcquisitionJobs_AcquisitionJobId",
                        column: x => x.AcquisitionJobId,
                        principalTable: "AcquisitionJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AcquisitionJobItems_AiTools_AiToolId",
                        column: x => x.AiToolId,
                        principalTable: "AiTools",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ToolSources_Schedule",
                table: "ToolSources",
                columns: new[] { "IsActive", "IsScheduled", "NextRunAt" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_ToolSources_ConsecutiveFailures",
                table: "ToolSources",
                sql: "[ConsecutiveFailures] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ToolSources_ScheduledRequiresInterval",
                table: "ToolSources",
                sql: "[IsScheduled] = 0 OR ([ScheduleIntervalMinutes] IS NOT NULL AND [ScheduleIntervalMinutes] > 0)");

            migrationBuilder.AddCheckConstraint(
                name: "CK_ToolSources_ScheduleInterval",
                table: "ToolSources",
                sql: "[ScheduleIntervalMinutes] IS NULL OR [ScheduleIntervalMinutes] > 0");

            migrationBuilder.CreateIndex(
                name: "UX_AiTools_NormalizedOfficialUrl",
                table: "AiTools",
                column: "NormalizedOfficialUrl",
                unique: true,
                filter: "[NormalizedOfficialUrl] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionJobItems_AiToolId",
                table: "AcquisitionJobItems",
                column: "AiToolId");

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionJobItems_JobId_Outcome",
                table: "AcquisitionJobItems",
                columns: new[] { "AcquisitionJobId", "Outcome" });

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionJobs_CreatedAt",
                table: "AcquisitionJobs",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionJobs_CreatedByUserId",
                table: "AcquisitionJobs",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionJobs_Pending",
                table: "AcquisitionJobs",
                columns: new[] { "Status", "NextAttemptAt", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionJobs_Processing",
                table: "AcquisitionJobs",
                columns: new[] { "Status", "ProcessingStartedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AcquisitionJobs_Source_Status",
                table: "AcquisitionJobs",
                columns: new[] { "SourceId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AcquisitionJobItems");

            migrationBuilder.DropTable(
                name: "AcquisitionJobs");

            migrationBuilder.DropIndex(
                name: "IX_ToolSources_Schedule",
                table: "ToolSources");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ToolSources_ConsecutiveFailures",
                table: "ToolSources");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ToolSources_ScheduledRequiresInterval",
                table: "ToolSources");

            migrationBuilder.DropCheckConstraint(
                name: "CK_ToolSources_ScheduleInterval",
                table: "ToolSources");

            migrationBuilder.DropIndex(
                name: "UX_AiTools_NormalizedOfficialUrl",
                table: "AiTools");

            migrationBuilder.DropColumn(
                name: "AdapterKey",
                table: "ToolSources");

            migrationBuilder.DropColumn(
                name: "ConfigurationJson",
                table: "ToolSources");

            migrationBuilder.DropColumn(
                name: "ConsecutiveFailures",
                table: "ToolSources");

            migrationBuilder.DropColumn(
                name: "IsScheduled",
                table: "ToolSources");

            migrationBuilder.DropColumn(
                name: "LastErrorSummary",
                table: "ToolSources");

            migrationBuilder.DropColumn(
                name: "LastSuccessAt",
                table: "ToolSources");

            migrationBuilder.DropColumn(
                name: "NextRunAt",
                table: "ToolSources");

            migrationBuilder.DropColumn(
                name: "ScheduleIntervalMinutes",
                table: "ToolSources");

            migrationBuilder.DropColumn(
                name: "NormalizedOfficialUrl",
                table: "AiTools");
        }
    }
}
